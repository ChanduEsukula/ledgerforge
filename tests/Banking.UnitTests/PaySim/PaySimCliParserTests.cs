using Banking.Application.PaySim;
using FluentAssertions;

namespace Banking.UnitTests.PaySim;

public sealed class PaySimCliParserTests
{
    [Fact]
    public void IsPaySimImportCommand_WithStandardCommand_ReturnsTrue()
    {
        var args = new[] { "paysim-import", "--file", "data.csv", "--batch-key", "b1" };
        PaySimCliParser.IsPaySimImportCommand(args).Should().BeTrue();
    }

    [Fact]
    public void IsPaySimImportCommand_WithLeadingConfigSwitches_ReturnsTrue()
    {
        var args = new[] { "--PaySimImport:Enabled=true", "paysim-import", "--file", "data.csv", "--batch-key", "b1" };
        PaySimCliParser.IsPaySimImportCommand(args).Should().BeTrue();
    }

    [Fact]
    public void IsPaySimImportCommand_WithLeadingEnvironmentSwitch_ReturnsTrue()
    {
        var args1 = new[] { "--environment", "Development", "paysim-import", "--file", "data.csv", "--batch-key", "b1" };
        PaySimCliParser.IsPaySimImportCommand(args1).Should().BeTrue();

        var args2 = new[] { "--environment=Development", "paysim-import", "--file", "data.csv", "--batch-key", "b1" };
        PaySimCliParser.IsPaySimImportCommand(args2).Should().BeTrue();

        var args3 = new[] { "-e", "Development", "paysim-import", "--file", "data.csv", "--batch-key", "b1" };
        PaySimCliParser.IsPaySimImportCommand(args3).Should().BeTrue();
    }

    [Fact]
    public void IsPaySimImportCommand_WithLeadingUrlsSwitch_ReturnsTrue()
    {
        var args = new[] { "--urls", "http://localhost:5000", "paysim-import", "--file", "data.csv", "--batch-key", "b1" };
        PaySimCliParser.IsPaySimImportCommand(args).Should().BeTrue();
    }

    [Fact]
    public void IsPaySimImportCommand_WhenCommandNameIsSwitchValue_ReturnsFalse()
    {
        // When 'paysim-import' is passed as the environment name, it should not be treated as the command verb
        var args = new[] { "--environment", "paysim-import" };
        PaySimCliParser.IsPaySimImportCommand(args).Should().BeFalse();
    }

    [Fact]
    public void IsPaySimImportCommand_WithNoArgsOrStandardSwitches_ReturnsFalse()
    {
        PaySimCliParser.IsPaySimImportCommand(Array.Empty<string>()).Should().BeFalse();
        PaySimCliParser.IsPaySimImportCommand(null!).Should().BeFalse();
        PaySimCliParser.IsPaySimImportCommand(new[] { "--environment", "Development" }).Should().BeFalse();
        PaySimCliParser.IsPaySimImportCommand(new[] { "--urls", "http://0.0.0.0:8080" }).Should().BeFalse();
    }

    [Fact]
    public void TryParse_WithValidRequiredParameters_UsesDefaults()
    {
        var args = new[] { "paysim-import", "--file", "path/to/data.csv", "--batch-key", "batch-alpha" };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeTrue();
        errorMessage.Should().BeNull();
        result.Should().NotBeNull();
        result!.File.Should().Be("path/to/data.csv");
        result.BatchKey.Should().Be("batch-alpha");
        result.BootstrapMode.Should().Be(PaySimBootstrapFundingMode.ZeroInitialBalance);
        result.MaxRows.Should().Be(1000);
    }

    [Fact]
    public void TryParse_WithAllParametersSpaceSeparated_ParsesSuccessfully()
    {
        var args = new[]
        {
            "paysim-import",
            "--file", "data.csv",
            "--batch-key", "batch-beta",
            "--bootstrap-mode", "ExplicitSimulationBootstrapFromFirstObservedBalance",
            "--max-rows", "5000"
        };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result!.File.Should().Be("data.csv");
        result.BatchKey.Should().Be("batch-beta");
        result.BootstrapMode.Should().Be(PaySimBootstrapFundingMode.ExplicitSimulationBootstrapFromFirstObservedBalance);
        result.MaxRows.Should().Be(5000);
    }

    [Fact]
    public void TryParse_WithEqualsSyntaxAndInterleavedSwitches_ParsesSuccessfully()
    {
        var args = new[]
        {
            "--environment", "Development",
            "--PaySimImport:Enabled=true",
            "paysim-import",
            "--file=data.csv",
            "--batch-key=batch-gamma",
            "--bootstrap-mode=zeroinitialbalance",
            "--max-rows=250"
        };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result!.File.Should().Be("data.csv");
        result.BatchKey.Should().Be("batch-gamma");
        result.BootstrapMode.Should().Be(PaySimBootstrapFundingMode.ZeroInitialBalance);
        result.MaxRows.Should().Be(250);
    }

    [Fact]
    public void TryParse_MissingFile_ReturnsFalse()
    {
        var args = new[] { "paysim-import", "--batch-key", "batch-1" };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeFalse();
        result.Should().BeNull();
        errorMessage.Should().Contain("Missing required parameters");
    }

    [Fact]
    public void TryParse_MissingBatchKey_ReturnsFalse()
    {
        var args = new[] { "paysim-import", "--file", "data.csv" };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeFalse();
        result.Should().BeNull();
        errorMessage.Should().Contain("Missing required parameters");
    }

    [Fact]
    public void TryParse_InvalidBootstrapMode_ReturnsFalse()
    {
        var args = new[] { "paysim-import", "--file", "data.csv", "--batch-key", "b1", "--bootstrap-mode", "InvalidMode" };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeFalse();
        result.Should().BeNull();
        errorMessage.Should().Contain("Invalid --bootstrap-mode 'InvalidMode'");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("not-a-number")]
    public void TryParse_InvalidMaxRows_ReturnsFalse(string invalidRows)
    {
        var args = new[] { "paysim-import", "--file", "data.csv", "--batch-key", "b1", "--max-rows", invalidRows };

        var success = PaySimCliParser.TryParse(args, out var result, out var errorMessage);

        success.Should().BeFalse();
        result.Should().BeNull();
        errorMessage.Should().Contain("Invalid --max-rows");
    }
}
