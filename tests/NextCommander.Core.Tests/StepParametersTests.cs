using NextCommander.Core.Commands;

namespace NextCommander.Core.Tests;

/// <summary>A recorded macro's dialog answers as step parameters, and steps run one by one.</summary>
public sealed class StepParametersTests
{
    [Fact]
    public void Answers_survive_spaces_commas_and_letters()
    {
        var written = StepParameters.Write(("target", @"<other>\Yıl 2025, raporlar\"), ("verify", "1"), ("filter", null));
        Assert.DoesNotContain(",", written, StringComparison.Ordinal);
        var read = StepParameters.Read(written)!;
        Assert.Equal(@"<other>\Yıl 2025, raporlar\", read["target"]);
        Assert.True(read.Bool("verify", false));
        Assert.False(read.ContainsKey("filter"));
        Assert.Null(StepParameters.Read("plain text"));
        Assert.Null(StepParameters.Read(null));
    }

    [Fact]
    public void Targets_are_kept_relative_to_the_panels()
    {
        Assert.Equal(@"<other>\", StepParameters.RelativeTarget(@"D:\Target\", @"D:\Target", @"C:\Source"));
        Assert.Equal(@"<other>\a.txt", StepParameters.RelativeTarget(@"D:\target\a.txt", @"D:\Target", @"C:\Source"));
        Assert.Equal(@"<here>\copy.txt", StepParameters.RelativeTarget(@"C:\Source\copy.txt", @"D:\Target", @"C:\Source"));
        Assert.Equal(@"D:\TargetX\a.txt", StepParameters.RelativeTarget(@"D:\TargetX\a.txt", @"D:\Target", @"C:\Source"));
        Assert.Equal(@"E:\New\a.txt", StepParameters.AbsoluteTarget(@"<other>\a.txt", @"E:\New\", @"C:\x"));
        Assert.Equal(@"C:\x\b", StepParameters.AbsoluteTarget(@"<here>\b", @"E:\New", @"C:\x"));
    }

    [Fact]
    public async Task A_step_keeps_its_commas_and_both_events_are_raised_once()
    {
        var registry = new CommandRegistry();
        var got = new List<string?>();
        var events = new List<string>();
        registry.Register("nc_Inner", "inner", p =>
        {
            got.Add("inner " + p);
            return Task.CompletedTask;
        });
        registry.Register("nc_Outer", "outer", async p =>
        {
            got.Add(p);
            Assert.True(CommandRegistry.IsRunningCommand);
            await registry.ExecuteStepAsync("nc_Inner", "x");
        });
        registry.Executing += (_, c) => events.Add("start " + c.Name);
        registry.Executed += (_, c) => events.Add("end " + c.Name);
        Assert.True(await registry.ExecuteStepAsync("nc_Outer", "a, b"));
        Assert.Equal(["a, b", "inner x"], got);
        Assert.Equal(["start nc_Outer", "end nc_Outer"], events); // the inner command is not told
        Assert.False(CommandRegistry.IsRunningCommand);
        Assert.False(await registry.ExecuteStepAsync("nc_Unknown", null));
        Assert.Equal(("nc_Copy", "target=x y"), CommandRegistry.ParseStep(" nc_Copy target=x y "));
    }
}
