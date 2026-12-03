using System;
using NUnit.Framework;
using SpaceCasino.Network;

public sealed class LocalTestLaunchTests
{
    static string[] Valid() => new[] { "-localnet", "-localnet-role", "client", "-localnet-port", "43021", "-localnet-host-id", "1001", "-localnet-client-id", "1002", "-localnet-session", "0123456789abcdef0123456789abcdef" };
    [Test] public void 明示した役割とポートとIDを分離する()
    {
        var options = LocalTestLaunchOptions.Parse(Valid());
        Assert.That(options.IsHost, Is.False); Assert.That(options.Port, Is.EqualTo(43021));
        Assert.That(options.HostId, Is.EqualTo(1001UL)); Assert.That(options.ClientId, Is.EqualTo(1002UL));
    }
    [TestCase("0")][TestCase("1023")][TestCase("65536")][TestCase("not-a-port")]
    public void 不正ポートは拒否する(string port)
    {
        var args = Valid(); args[4] = port;
        Assert.Throws<ArgumentException>(() => LocalTestLaunchOptions.Parse(args));
    }
    [Test] public void 重複した引数を拒否する()
    {
        Assert.Throws<ArgumentException>(() => LocalTestLaunchOptions.Parse(new System.Collections.Generic.List<string>(Valid()) { "-localnet-role", "host" }.ToArray()));
    }
    [Test] public void 同じホストゲストIDは拒否する()
    {
        var args = Valid(); args[8] = args[6];
        Assert.Throws<ArgumentException>(() => LocalTestLaunchOptions.Parse(args));
    }
    [Test] public void 空のグループ識別子を拒否する()
    {
        var args = Valid(); args[10] = "";
        Assert.Throws<ArgumentException>(() => LocalTestLaunchOptions.Parse(args));
    }
}
