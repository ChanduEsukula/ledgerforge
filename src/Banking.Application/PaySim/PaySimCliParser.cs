namespace Banking.Application.PaySim;

public sealed record PaySimCliArgs(
    string File,
    string BatchKey,
    PaySimBootstrapFundingMode BootstrapMode,
    int MaxRows);

public static class PaySimCliParser
{
    public static bool IsPaySimImportCommand(string[] args)
    {
        if (args is null || args.Length == 0)
        {
            return false;
        }

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg.StartsWith('-'))
            {
                // Skip options that take a value in the next token
                if (!arg.Contains('=') && i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                {
                    if (IsOptionWithValue(arg))
                    {
                        i++; // skip value
                    }
                }
                continue;
            }

            if (string.Equals(arg, "paysim-import", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOptionWithValue(string arg) =>
        string.Equals(arg, "--environment", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "-e", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--urls", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--file", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--batch-key", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--bootstrap-mode", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--max-rows", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--contentRoot", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "--applicationName", StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(
        string[] args,
        out PaySimCliArgs? result,
        out string? errorMessage)
    {
        result = null;
        errorMessage = null;

        string? file = null;
        string? batchKey = null;
        var bootstrapMode = PaySimBootstrapFundingMode.ZeroInitialBalance;
        var maxRows = 1000;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (string.Equals(arg, "paysim-import", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (arg.StartsWith("--file=", StringComparison.OrdinalIgnoreCase))
            {
                file = arg["--file=".Length..];
            }
            else if (string.Equals(arg, "--file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                file = args[++i];
            }
            else if (arg.StartsWith("--batch-key=", StringComparison.OrdinalIgnoreCase))
            {
                batchKey = arg["--batch-key=".Length..];
            }
            else if (string.Equals(arg, "--batch-key", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                batchKey = args[++i];
            }
            else if (arg.StartsWith("--bootstrap-mode=", StringComparison.OrdinalIgnoreCase))
            {
                var modeStr = arg["--bootstrap-mode=".Length..];
                if (Enum.TryParse<PaySimBootstrapFundingMode>(modeStr, true, out var mode))
                {
                    bootstrapMode = mode;
                }
                else
                {
                    errorMessage = $"Invalid --bootstrap-mode '{modeStr}'. Allowed: ZeroInitialBalance, ExplicitSimulationBootstrapFromFirstObservedBalance";
                    return false;
                }
            }
            else if (string.Equals(arg, "--bootstrap-mode", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var modeStr = args[++i];
                if (Enum.TryParse<PaySimBootstrapFundingMode>(modeStr, true, out var mode))
                {
                    bootstrapMode = mode;
                }
                else
                {
                    errorMessage = $"Invalid --bootstrap-mode '{modeStr}'. Allowed: ZeroInitialBalance, ExplicitSimulationBootstrapFromFirstObservedBalance";
                    return false;
                }
            }
            else if (arg.StartsWith("--max-rows=", StringComparison.OrdinalIgnoreCase))
            {
                var rowsStr = arg["--max-rows=".Length..];
                if (int.TryParse(rowsStr, out var rows) && rows > 0)
                {
                    maxRows = rows;
                }
                else
                {
                    errorMessage = $"Invalid --max-rows '{rowsStr}'. Must be a positive integer.";
                    return false;
                }
            }
            else if (string.Equals(arg, "--max-rows", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var rowsStr = args[++i];
                if (int.TryParse(rowsStr, out var rows) && rows > 0)
                {
                    maxRows = rows;
                }
                else
                {
                    errorMessage = $"Invalid --max-rows '{rowsStr}'. Must be a positive integer.";
                    return false;
                }
            }
            else if (arg.StartsWith("--PaySimImport:", StringComparison.OrdinalIgnoreCase) ||
                     arg.StartsWith("--environment", StringComparison.OrdinalIgnoreCase) ||
                     arg.StartsWith("-e", StringComparison.OrdinalIgnoreCase) ||
                     arg.StartsWith("--urls", StringComparison.OrdinalIgnoreCase))
            {
                if (!arg.Contains('=') && i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                {
                    i++;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(file) || string.IsNullOrWhiteSpace(batchKey))
        {
            errorMessage = "Missing required parameters --file and/or --batch-key.\nUsage: dotnet run --project src/Banking.Api -- paysim-import --file <path> --batch-key <key> [--bootstrap-mode <mode>] [--max-rows <n>]";
            return false;
        }

        result = new PaySimCliArgs(file, batchKey, bootstrapMode, maxRows);
        return true;
    }
}
