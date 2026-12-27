using Cxm.Core.Sessions;

namespace Cxm.Tests.Sessions;

public sealed class ResumeArgumentsTests
{
    public static TheoryData<string[], string?, string[]?> Cases => new()
    {
        { [], "id1", ["resume", "id1"] },
        { ["-m", "gpt-x", "sửa lỗi"], "id1", ["resume", "id1", "-m", "gpt-x"] },
        { ["-s", "read-only", "--search"], "id1", ["resume", "id1", "-s", "read-only", "--search"] },
        { ["--sandbox=read-only", "việc"], "id1", ["resume", "id1", "--sandbox=read-only"] },
        { ["resume", "id0", "-p", "work"], "id1", ["resume", "id1", "-p", "work"] },
        { ["resume", "--last", "--all", "tiếp đi"], "id1", ["resume", "id1"] },
        { ["-i", "a.png", "--image=b.png", "xem"], "id1", ["resume", "id1"] },
        { ["-c", "a=1", "-c", "b=2", "--no-daemon"], "id1", ["resume", "id1", "-c", "a=1", "-c", "b=2"] },
        { ["-m", "gpt-x", "--", "--lạ"], "id1", ["resume", "id1", "-m", "gpt-x"] },
        { [], null, null },
        { ["--co-moi-la", "x"], "id1", null },
        { ["-s"], "id1", null },
        { ["exec", "việc"], "id1", null },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Build(string[] original, string? session, string[]? expected) => Assert.Equal(expected, ResumeArguments.Build(original, session));

    [Fact]
    public void WithModel_replaces_every_way_to_choose_a_model()
    {
        Assert.Equal(["resume", "id1", "-s", "read-only", "-m", "new"],
            ResumeArguments.WithModel(["resume", "id1", "-m", "old", "--model=older", "-s", "read-only"], "new"));
        Assert.Equal(["-m", "new", "--", "-m là gì"], ResumeArguments.WithModel(["--", "-m là gì"], "new"));
    }
}
