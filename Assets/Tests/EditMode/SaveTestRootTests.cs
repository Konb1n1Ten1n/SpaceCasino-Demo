using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;

public sealed class SaveTestRootTests
{
    private string m_Original;
    private string m_Test;
    private string m_Junction;

    [SetUp]
    public void SetUp()
    {
        string basePath = Path.Combine(Path.GetTempPath(), "SpaceCasinoSaveRoot-" + Guid.NewGuid().ToString("N"));
        m_Original = Path.Combine(basePath, "original");
        m_Test = Path.Combine(basePath, "test");
        m_Junction = null;
        Directory.CreateDirectory(m_Original);
        Directory.CreateDirectory(m_Test);
        File.WriteAllText(Path.Combine(m_Test, ".spacecasino-test-root"), "SpaceCasino test data v1");
    }

    [TearDown]
    public void TearDown()
    {
        if (m_Junction != null && Directory.Exists(m_Junction)) new DirectoryInfo(m_Junction).Delete();
        Directory.Delete(Path.GetDirectoryName(m_Test), true);
    }

    private string Resolve(params string[] args)
    {
        var method = typeof(SaveSystemConfig).GetMethod("ResolvePersistentRoot", BindingFlags.NonPublic | BindingFlags.Static);
        try { return (string)method.Invoke(null, new object[] { args, m_Original }); }
        catch (TargetInvocationException e) { throw e.InnerException; }
    }

    [Test]
    public void WithoutOptionKeepsOriginalRoot() => Assert.That(Resolve("game.exe", "-logFile", "log.txt"), Is.EqualTo(m_Original));

    [Test]
    public void MarkedAbsoluteRootIsIsolated() => Assert.That(Resolve("game.exe", "-spacecasinoTestDataRoot", m_Test), Is.EqualTo(m_Test));

    [Test]
    public void MissingValueIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("game.exe", "-spacecasinoTestDataRoot"));

    [Test]
    public void DuplicateOptionIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Test, "-spacecasinoTestDataRoot", m_Test));

    [Test]
    public void RelativeRootIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", "test"));

    [Test]
    public void OriginalRootIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Original));

    [Test]
    public void OriginalChildIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", Path.Combine(m_Original, "child")));

    [Test]
    public void OriginalParentIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", Path.GetDirectoryName(m_Original)));

    [Test, Platform(Include = "Win")]
    public void ExtendedOriginalPathIsRejected()
    {
        File.WriteAllText(Path.Combine(m_Original, ".spacecasino-test-root"), "SpaceCasino test data v1");
        Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", "\\\\?\\" + m_Original));
    }

    [Test, Platform(Include = "Win")]
    public void OriginalTrailingDotIsRejected()
    {
        File.WriteAllText(Path.Combine(m_Original, ".spacecasino-test-root"), "SpaceCasino test data v1");
        Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Original + "."));
    }

    [Test]
    public void MissingDirectoryIsRejected() => Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", Path.Combine(m_Test, "missing")));

    [Test]
    public void UnmarkedRootIsRejected()
    {
        File.Delete(Path.Combine(m_Test, ".spacecasino-test-root"));
        Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Test));
    }

    [Test]
    public void WrongMarkerIsRejected()
    {
        File.WriteAllText(Path.Combine(m_Test, ".spacecasino-test-root"), "other");
        Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Test));
    }

    [Test, Platform(Include = "Win")]
    public void NestedJunctionCannotReachOriginal()
    {
        string nested = Path.Combine(m_Test, "LocalGuest");
        Directory.CreateDirectory(nested);
        m_Junction = Path.Combine(nested, ".cache");
        var info = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(System.Environment.SystemDirectory, "cmd.exe"),
            "/c mklink /J \"" + m_Junction + "\" \"" + m_Original + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (var process = System.Diagnostics.Process.Start(info))
        {
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.That(process.ExitCode, Is.Zero, output + error);
        }
        Assert.That(File.GetAttributes(m_Junction) & FileAttributes.ReparsePoint, Is.EqualTo(FileAttributes.ReparsePoint));
        Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Test));
        Assert.That(Directory.GetFileSystemEntries(m_Original), Is.Empty);
    }

    [TestCase("slot.dat"), TestCase("slot.dat.tmp"), Platform(Include = "Win")]
    public void HardLinkedFileCannotReachOriginal(string name)
    {
        string originalFile = Path.Combine(m_Original, name);
        string linkedFile = Path.Combine(m_Test, name);
        File.WriteAllText(originalFile, "original");
        var info = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(System.Environment.SystemDirectory, "cmd.exe"),
            "/c mklink /H \"" + linkedFile + "\" \"" + originalFile + "\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using (var process = System.Diagnostics.Process.Start(info))
        {
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.That(process.ExitCode, Is.Zero, output + error);
        }
        Assert.Throws<ArgumentException>(() => Resolve("-spacecasinoTestDataRoot", m_Test));
        Assert.That(File.ReadAllText(originalFile), Is.EqualTo("original"));
    }
}
