using Jint.Runtime;
using NextCommander.App.Services;

namespace NextCommander.App.Tests;

public sealed class ScriptLimitTests
{
    [Fact]
    public void A_script_that_never_ends_stops_with_an_error()
    {
        var engine = ScriptRunner.NewEngine(CancellationToken.None, maxStatements: 10_000);

        var ex = Assert.ThrowsAny<Exception>(() => engine.Execute("while (true) { }"));

        Assert.IsType<StatementsCountOverflowException>(ex);
    }

    [Fact]
    public void A_cancelled_script_stops()
    {
        using var cts = new CancellationTokenSource();
        var engine = ScriptRunner.NewEngine(cts.Token);
        cts.Cancel();

        Assert.ThrowsAny<Exception>(() => engine.Execute("var i = 0; while (true) { i++; }"));
    }

    [Fact]
    public void A_short_script_runs()
    {
        var engine = ScriptRunner.NewEngine(CancellationToken.None);

        Assert.Equal(55d, engine.Evaluate("var s = 0; for (var i = 1; i <= 10; i++) { s += i; } s").ToObject());
    }
}
