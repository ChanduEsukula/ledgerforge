using System.Security.Cryptography;
using System.Text;
using Banking.Infrastructure.PaySim;
using FluentAssertions;

namespace Banking.UnitTests.PaySim;

public sealed class PaySimCsvParserTests
{
    private const string Header = PaySimCsvParser.ExpectedHeader;

    [Fact]
    public async Task ParseAsync_ValidCsv_ParsesCorrectly()
    {
        var csv = $"{Header}\n" +
                  "1,PAYMENT,1060.31,C427470487,1089.00,28.69,M427211336,0.00,0.00,0,0\n" +
                  "1,TRANSFER,181.00,C1305486145,181.00,0.00,C553264065,0.00,0.00,1,0\n" +
                  "2,CASH_OUT,181.00,C840083671,181.00,0.00,M38997010,21182.00,0.00,1,1\n";

        using var reader = new StringReader(csv);
        var rows = new List<PaySimParsedRow>();

        await foreach (var row in PaySimCsvParser.ParseAsync(reader))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(3);

        rows[0].SourceRowNumber.Should().Be(2);
        rows[0].IsValid.Should().BeTrue();
        rows[0].Step.Should().Be(1);
        rows[0].Type.Should().Be("PAYMENT");
        rows[0].Amount.Should().Be(1060.31m);
        rows[0].NameOrig.Should().Be("C427470487");
        rows[0].OldBalanceOrig.Should().Be(1089.00m);
        rows[0].NewBalanceOrig.Should().Be(28.69m);
        rows[0].NameDest.Should().Be("M427211336");
        rows[0].OldBalanceDest.Should().Be(0.00m);
        rows[0].NewBalanceDest.Should().Be(0.00m);
        rows[0].IsFraud.Should().BeFalse();
        rows[0].IsFlaggedFraud.Should().BeFalse();

        rows[1].SourceRowNumber.Should().Be(3);
        rows[1].IsValid.Should().BeTrue();
        rows[1].Type.Should().Be("TRANSFER");
        rows[1].IsFraud.Should().BeTrue();
        rows[1].IsFlaggedFraud.Should().BeFalse();

        rows[2].SourceRowNumber.Should().Be(4);
        rows[2].IsValid.Should().BeTrue();
        rows[2].Step.Should().Be(2);
        rows[2].IsFraud.Should().BeTrue();
        rows[2].IsFlaggedFraud.Should().BeTrue();
    }

    [Fact]
    public async Task ParseAsync_WithUtf8Bom_StripsBomAndParsesHeader()
    {
        var csv = $"\uFEFF{Header}\n1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0\n";
        using var reader = new StringReader(csv);

        var rows = new List<PaySimParsedRow>();
        await foreach (var row in PaySimCsvParser.ParseAsync(reader))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(1);
        rows[0].IsValid.Should().BeTrue();
        rows[0].Type.Should().Be("TRANSFER");
    }

    [Fact]
    public async Task ParseAsync_InvalidHeader_ThrowsInvalidOperationException()
    {
        var csv = "step,type,amount\n1,TRANSFER,50.00\n";
        using var reader = new StringReader(csv);

        var act = async () =>
        {
            await foreach (var _ in PaySimCsvParser.ParseAsync(reader))
            {
            }
        };

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Invalid PaySim CSV header*");
    }

    [Fact]
    public async Task ParseAsync_DecreasingStep_MarksRowInvalid()
    {
        var csv = $"{Header}\n" +
                  "2,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0\n" +
                  "1,TRANSFER,50.00,C1,50.00,0.00,C2,50.00,100.00,0,0\n";
        using var reader = new StringReader(csv);

        var rows = new List<PaySimParsedRow>();
        await foreach (var row in PaySimCsvParser.ParseAsync(reader))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(2);
        rows[0].IsValid.Should().BeTrue();
        rows[1].IsValid.Should().BeFalse();
        rows[1].ErrorReason.Should().Contain("decreases from previous step");
    }

    [Theory]
    [InlineData("-10.00")]
    [InlineData("0.00")]
    [InlineData("0")]
    [InlineData("10.123")]
    [InlineData("invalid")]
    public async Task ParseAsync_InvalidAmount_MarksRowInvalid(string amount)
    {
        var csv = $"{Header}\n1,TRANSFER,{amount},C1,100.00,50.00,C2,0.00,50.00,0,0\n";
        using var reader = new StringReader(csv);

        var rows = new List<PaySimParsedRow>();
        await foreach (var row in PaySimCsvParser.ParseAsync(reader))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(1);
        rows[0].IsValid.Should().BeFalse();
        rows[0].ErrorReason.Should().Contain("Amount must be greater than zero");
    }

    [Fact]
    public async Task ParseAsync_TransferWithMerchantParticipant_MarksRowInvalid()
    {
        var csv = $"{Header}\n1,TRANSFER,50.00,M1,100.00,50.00,C2,0.00,50.00,0,0\n";
        using var reader = new StringReader(csv);

        var rows = new List<PaySimParsedRow>();
        await foreach (var row in PaySimCsvParser.ParseAsync(reader))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(1);
        rows[0].IsValid.Should().BeFalse();
        rows[0].ErrorReason.Should().Contain("TRANSFER transaction participants must both have customer identifiers starting with 'C'");
    }

    [Fact]
    public async Task ParseAsync_ComputesCorrectRawRowSha256()
    {
        const string rawLine = "1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0";
        var expectedSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawLine)));

        var csv = $"{Header}\n{rawLine}\n";
        using var reader = new StringReader(csv);

        var rows = new List<PaySimParsedRow>();
        await foreach (var row in PaySimCsvParser.ParseAsync(reader))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(1);
        rows[0].RawRowSha256.Should().Be(expectedSha256);
    }

    [Fact]
    public async Task ParseAsync_CancellationRequested_CancelsImmediately()
    {
        var csv = $"{Header}\n1,TRANSFER,50.00,C1,100.00,50.00,C2,0.00,50.00,0,0\n";
        using var reader = new StringReader(csv);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () =>
        {
            await foreach (var _ in PaySimCsvParser.ParseAsync(reader, cts.Token))
            {
            }
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
