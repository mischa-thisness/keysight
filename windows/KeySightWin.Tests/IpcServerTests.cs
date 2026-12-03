using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using KeySightWin.Engine;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>The CLI named pipe: current-user-only ACL, owner check, and an instance always listening.</summary>
public class IpcServerTests
{
    private static string UniquePipeName() => "KeySightWin_IPC_test_" + Guid.NewGuid().ToString("N");

    [Fact]
    public void PipeSecurity_AllowsOnlyTheCurrentUserAndDeniesNetworkLogons()
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var ps = KeySightIpcServer.BuildPipeSecurity();
        Assert.Equal(user, ps.GetOwner(typeof(SecurityIdentifier)));

        var rules = ps.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var allows = rules.Where(r => r.AccessControlType == AccessControlType.Allow).ToList();
        Assert.Single(allows);
        Assert.Equal(user, allows[0].IdentityReference);

        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny && network.Equals(r.IdentityReference));
        var authUsers = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        Assert.DoesNotContain(rules, r => authUsers.Equals(r.IdentityReference));
    }

    [Fact]
    public async Task Server_AnswersRepeatedCommandsFromTheCurrentUser()
    {
        string name = UniquePipeName();
        int calls = 0;
        using var server = new KeySightIpcServer(cmd =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult("{\"echo\":\"" + cmd + "\"}");
        }, name);

        for (int i = 0; i < 3; i++)
        {
            string reply = await Task.Run(() => KeySightIpcServer.SendCommand(name, "status " + i, 3000));
            Assert.Equal("{\"echo\":\"status " + i + "\"}\n", reply);
        }
        Assert.Equal(3, calls);
    }
}
