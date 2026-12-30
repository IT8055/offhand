using System.Xml.Linq;
using Offhand.App;
using Offhand.SignIn;
using Xunit;

namespace Offhand.Tests;

public class AdminStartTests
{
    const string User = "S-1-5-21-1111111111-222222222-3333333333-1001";

    [Fact]
    public void The_task_starts_the_protected_copy_for_one_user_only()
    {
        var task = XDocument.Parse(AdminStart.Describe(User, SignInPlace.Installed.Program)).Root!;
        string Of(string name) => task.Descendants().Single(e => e.Name.LocalName == name).Value;
        Assert.Equal($"\"{SignInPlace.Installed.Program}\"", Of("Command"));
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), SignInPlace.Installed.Program);
        Assert.Equal("--from-task --minimized", Of("Arguments"));
        Assert.Equal("HighestAvailable", Of("RunLevel"));
        Assert.Equal("InteractiveToken", Of("LogonType"));
        Assert.All(task.Descendants().Where(e => e.Name.LocalName == "UserId"), e => Assert.Equal(User, e.Value));
        Assert.Equal("PT0S", Of("ExecutionTimeLimit")); // otherwise Windows stops it after three days
    }

    [Fact]
    public void A_path_cannot_change_the_task() => Assert.Equal("\"C:\\A & B\\<x>.exe\"",
        XDocument.Parse(AdminStart.Describe(User, "C:\\A & B\\<x>.exe")).Descendants().Single(e => e.Name.LocalName == "Command").Value);

    [Theory]
    [InlineData("")]
    [InlineData("S-1-5-18")]
    [InlineData("S-1-5-32-544")]
    [InlineData("S-1-5-21-1-2-3-1001)(A;;FA;;;WD")]
    [InlineData("garbage")]
    public void Only_a_real_user_gets_a_task(string user) => Assert.Throws<InvalidDataException>(() => AdminStart.Add(user, "x.exe"));

    [Fact]
    public void The_user_of_this_pc_is_recognised() => Assert.Matches(@"^S-1-(5-21|12-1)(-\d+){4}$", AdminStart.CurrentUser);
}
