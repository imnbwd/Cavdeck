using Xunit;

namespace Cavdeck.Cli.Tests;

public sealed class CommandRegistrationTests
{
    [Theory]
    [InlineData("connection")]
    [InlineData("bucket")]
    [InlineData("object")]
    [InlineData("transfer")]
    [InlineData("ls")]
    [InlineData("stat")]
    [InlineData("du")]
    [InlineData("analyze")]
    [InlineData("upload")]
    [InlineData("download")]
    [InlineData("cp")]
    [InlineData("mv")]
    [InlineData("rm")]
    [InlineData("presign")]
    public async Task RegisteredCommandsRetainHelp(string command)
    {
        var result = await CommandProcessTests.InvokeAsync(command, "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Output);
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("metadata", "Show object properties and HTTP and custom metadata.")]
    [InlineData("du", "Count current objects and their bytes in a bucket or prefix.")]
    [InlineData("analyze", "Analyze current object sizes, folders, file types and largest files.")]
    public async Task ObjectInspectionCommandsHaveEnglishHelp(string command, string description)
    {
        var result = await CommandProcessTests.InvokeAsync("object", command, "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains(description, result.Output);
        Assert.Empty(result.Error);
    }
}
