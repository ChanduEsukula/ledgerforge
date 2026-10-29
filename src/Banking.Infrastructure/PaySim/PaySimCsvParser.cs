using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Banking.Infrastructure.PaySim;

public static class PaySimCsvParser
{
    public const string ExpectedHeader =
        "step,type,amount,nameOrig,oldbalanceOrg,newbalanceOrig,nameDest,oldbalanceDest,newbalanceDest,isFraud,isFlaggedFraud";

    public static async IAsyncEnumerable<PaySimParsedRow> ParseFileAsync(
        string filePath,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"PaySim CSV file not found: {filePath}", filePath);
        }

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        await foreach (var row in ParseAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            yield return row;
        }
    }

    public static async IAsyncEnumerable<PaySimParsedRow> ParseAsync(
        TextReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var headerLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (headerLine is null)
        {
            throw new InvalidOperationException("PaySim CSV file is empty; expected header row.");
        }

        headerLine = headerLine.TrimStart('\uFEFF').Trim();
        if (!string.Equals(headerLine, ExpectedHeader, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Invalid PaySim CSV header. Expected: '{ExpectedHeader}', Actual: '{headerLine}'");
        }

        var lineNumber = 1;
        var lastValidStep = 1;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var sha256Hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line)));
            var parsed = ParseRow(lineNumber, line, sha256Hex, ref lastValidStep);
            yield return parsed;
        }
    }

    private static PaySimParsedRow ParseRow(int lineNumber, string line, string sha256Hex, ref int lastValidStep)
    {
        var parts = line.Split(',');
        if (parts.Length != 11)
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                $"Row contains {parts.Length} columns; expected 11.",
                null, null, null, null, null, null, null, null, null, null, null);
        }

        // 0: step
        if (!int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var step) || step < 1)
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "Step must be a positive integer.",
                null, null, null, null, null, null, null, null, null, null, null);
        }

        if (step < lastValidStep)
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                $"Step value {step} decreases from previous step {lastValidStep}.",
                step, null, null, null, null, null, null, null, null, null, null);
        }

        // 1: type
        var type = parts[1].Trim();
        if (string.IsNullOrWhiteSpace(type))
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "Type cannot be empty.",
                step, null, null, null, null, null, null, null, null, null, null);
        }

        // 2: amount
        var amountStr = parts[2].Trim();
        if (!decimal.TryParse(amountStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0
            || amount > 999_999_999.99m
            || HasMoreThanTwoDecimalPlaces(amountStr))
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "Amount must be greater than zero with at most two decimal places and within range.",
                step, type, null, null, null, null, null, null, null, null, null);
        }

        // 3: nameOrig
        var nameOrig = parts[3].Trim();
        if (string.IsNullOrWhiteSpace(nameOrig) || nameOrig.Length > 64)
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "nameOrig must be non-empty and at most 64 characters.",
                step, type, amount, null, null, null, null, null, null, null, null);
        }

        // 4: oldbalanceOrg
        var oldBalOrgStr = parts[4].Trim();
        if (!decimal.TryParse(oldBalOrgStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var oldbalanceOrg)
            || oldbalanceOrg < 0
            || oldbalanceOrg > 999_999_999.99m
            || HasMoreThanTwoDecimalPlaces(oldBalOrgStr))
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "oldbalanceOrg must be a non-negative decimal with at most two decimal places and within range.",
                step, type, amount, nameOrig, null, null, null, null, null, null, null);
        }

        // 5: newbalanceOrig
        var newBalOrigStr = parts[5].Trim();
        if (!decimal.TryParse(newBalOrigStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var newbalanceOrig)
            || newbalanceOrig < 0
            || newbalanceOrig > 999_999_999.99m
            || HasMoreThanTwoDecimalPlaces(newBalOrigStr))
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "newbalanceOrig must be a non-negative decimal with at most two decimal places and within range.",
                step, type, amount, nameOrig, oldbalanceOrg, null, null, null, null, null, null);
        }

        // 6: nameDest
        var nameDest = parts[6].Trim();
        if (string.IsNullOrWhiteSpace(nameDest) || nameDest.Length > 64)
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "nameDest must be non-empty and at most 64 characters.",
                step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, null, null, null, null, null);
        }

        // 7: oldbalanceDest
        var oldBalDestStr = parts[7].Trim();
        if (!decimal.TryParse(oldBalDestStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var oldbalanceDest)
            || oldbalanceDest < 0
            || oldbalanceDest > 999_999_999.99m
            || HasMoreThanTwoDecimalPlaces(oldBalDestStr))
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "oldbalanceDest must be a non-negative decimal with at most two decimal places and within range.",
                step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, nameDest, null, null, null, null);
        }

        // 8: newbalanceDest
        var newBalDestStr = parts[8].Trim();
        if (!decimal.TryParse(newBalDestStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var newbalanceDest)
            || newbalanceDest < 0
            || newbalanceDest > 999_999_999.99m
            || HasMoreThanTwoDecimalPlaces(newBalDestStr))
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "newbalanceDest must be a non-negative decimal with at most two decimal places and within range.",
                step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, nameDest, oldbalanceDest, null, null, null);
        }

        // 9: isFraud
        var isFraudStr = parts[9].Trim();
        bool isFraud;
        if (isFraudStr == "1") isFraud = true;
        else if (isFraudStr == "0") isFraud = false;
        else
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "isFraud must be 0 or 1.",
                step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, nameDest, oldbalanceDest, newbalanceDest, null, null);
        }

        // 10: isFlaggedFraud
        var isFlaggedFraudStr = parts[10].Trim();
        bool isFlaggedFraud;
        if (isFlaggedFraudStr == "1") isFlaggedFraud = true;
        else if (isFlaggedFraudStr == "0") isFlaggedFraud = false;
        else
        {
            return new PaySimParsedRow(
                lineNumber, line, sha256Hex, false,
                "isFlaggedFraud must be 0 or 1.",
                step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, nameDest, oldbalanceDest, newbalanceDest, isFraud, null);
        }

        // TRANSFER customer identifier requirement
        if (string.Equals(type, "TRANSFER", StringComparison.OrdinalIgnoreCase))
        {
            if (!nameOrig.StartsWith('C') || !nameDest.StartsWith('C'))
            {
                return new PaySimParsedRow(
                    lineNumber, line, sha256Hex, false,
                    "TRANSFER transaction participants must both have customer identifiers starting with 'C'.",
                    step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, nameDest, oldbalanceDest, newbalanceDest, isFraud, isFlaggedFraud);
            }
        }

        lastValidStep = step;

        return new PaySimParsedRow(
            lineNumber,
            line,
            sha256Hex,
            true,
            null,
            step,
            type,
            amount,
            nameOrig,
            oldbalanceOrg,
            newbalanceOrig,
            nameDest,
            oldbalanceDest,
            newbalanceDest,
            isFraud,
            isFlaggedFraud);
    }

    private static bool HasMoreThanTwoDecimalPlaces(string s)
    {
        var dotIndex = s.IndexOf('.');
        if (dotIndex < 0) return false;
        return (s.Length - dotIndex - 1) > 2;
    }
}
