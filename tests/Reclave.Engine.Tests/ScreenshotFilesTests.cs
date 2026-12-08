using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ScreenshotFilesTests
{
    [Fact]
    public void OverrideWinsAndDefaultEndsWithReclave()
    {
        Assert.Equal("shots", ScreenshotFiles.Directory("shots"));
        Assert.Equal("Reclave", Path.GetFileName(ScreenshotFiles.Directory(null)));
    }

    [Fact]
    public void NamesCarryMillisecondsAndCounter()
    {
        var stamp = new DateTime(2026, 10, 24, 22, 47, 48, 123, DateTimeKind.Local);
        Assert.Equal("screenshot-20261024-224748-123.png", ScreenshotFiles.Name(stamp, 0));
        Assert.Equal("screenshot-20261024-224748-123-1.png", ScreenshotFiles.Name(stamp, 1));
    }

    [Fact]
    public void ReserveNeverOverwrites()
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-shots-" + Guid.NewGuid());
        try
        {
            var stamp = new DateTime(2026, 10, 24, 22, 47, 48, 123, DateTimeKind.Local);
            var first = ScreenshotFiles.Reserve(directory, stamp);
            File.WriteAllText(first, "first");
            var second = ScreenshotFiles.Reserve(directory, stamp);
            Assert.NotEqual(first, second);
            Assert.Equal("first", File.ReadAllText(first));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ReserveSkipsTakenNamesWithoutOverwriting()
    {
        // ReviewV4 #243 (#189): taken names are skipped by the counter, never overwritten.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-shots-" + Guid.NewGuid());
        try
        {
            var stamp = new DateTime(2026, 10, 24, 22, 47, 48, 123, DateTimeKind.Local);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, ScreenshotFiles.Name(stamp, 0)), "zero");
            File.WriteAllText(Path.Combine(directory, ScreenshotFiles.Name(stamp, 1)), "one");
            var reserved = ScreenshotFiles.Reserve(directory, stamp);
            Assert.Equal(ScreenshotFiles.Name(stamp, 2), Path.GetFileName(reserved));
            Assert.Equal("zero", File.ReadAllText(Path.Combine(directory, ScreenshotFiles.Name(stamp, 0))));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ReserveGivesUpAfterAThousandTakenNames()
    {
        // ReviewV6 #286 (#243 rest): the attempt cap - with every name in the run
        // taken, Reserve throws instead of looping forever or overwriting.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-shots-" + Guid.NewGuid());
        try
        {
            var stamp = new DateTime(2026, 10, 24, 22, 47, 48, 123, DateTimeKind.Local);
            Directory.CreateDirectory(directory);
            for (var attempt = 0; attempt <= 1000; attempt++)
            {
                File.WriteAllText(Path.Combine(directory, ScreenshotFiles.Name(stamp, attempt)), "x");
            }
            Assert.Throws<IOException>(() => ScreenshotFiles.Reserve(directory, stamp));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ReserveFailsFastWhenTheNameIsADirectory()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        // ReviewV4 #243 (#189): a folder in the way is not a taken name - it surfaces at
        // once. Windows reports it as UnauthorizedAccessException, which never reaches the
        // IOException filter; the filter itself is pinned by ReserveRetriesOnlyTakenNames.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-shots-" + Guid.NewGuid());
        try
        {
            var stamp = new DateTime(2026, 10, 24, 22, 47, 48, 123, DateTimeKind.Local);
            Directory.CreateDirectory(Path.Combine(directory, ScreenshotFiles.Name(stamp, 0)));
            Assert.Throws<UnauthorizedAccessException>(() => ScreenshotFiles.Reserve(directory, stamp));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ReserveRetriesOnlyTakenNames()
    {
        // ReviewV6 #286 (#243 rest): an IOException with no file behind the name (a full
        // disk, a sharing violation) fails on the first attempt - the mutant without
        // File.Exists in the filter spun through a thousand and passed every other test.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-shots-" + Guid.NewGuid());
        var attempts = 0;
        try
        {
            var stamp = new DateTime(2026, 10, 24, 22, 47, 48, 123, DateTimeKind.Local);
            var failure = Assert.Throws<IOException>(() => ScreenshotFiles.Reserve(directory, stamp, _ =>
            {
                attempts++;
                throw new IOException("disk full");
            }));
            Assert.Equal("disk full", failure.Message);
            Assert.Equal(1, attempts);
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }

    [Fact]
    public void ReserveFailsFastWhenTheNameCannotBeCreated()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        // ReviewV3 №189: несоздаваемое имя (не коллизия) — отказ сразу, без попыток и остатков.
        // ReviewV6 #286 (#243 rest): the parent GUID folder is cleaned up too - each
        // run used to leave one empty enclave-shots-<guid> in TEMP.
        var parent = Path.Combine(Path.GetTempPath(), "enclave-shots-" + Guid.NewGuid());
        var directory = Path.Combine(parent, new string('x', 300));
        try
        {
            Assert.Throws<IOException>(() => ScreenshotFiles.Reserve(directory, DateTime.Now));
            Assert.False(Directory.Exists(directory));
        }
        finally { if (Directory.Exists(parent)) { Directory.Delete(parent, true); } }
    }

    [Fact]
    public void ReserveReportsIoErrors()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        var file = Path.GetTempFileName();
        try { Assert.Throws<IOException>(() => ScreenshotFiles.Reserve(Path.Combine(file, "shots"), DateTime.Now)); }
        finally { File.Delete(file); }
    }

    [Fact]
    public void SaveSafelyKeepsTheFileOnSuccess()
    {
        var file = Path.GetTempFileName();
        try
        {
            Assert.True(ScreenshotFiles.SaveSafely(file, path => File.WriteAllText(path, "shot")));
            Assert.Equal("shot", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void SaveSafelyDeletesThePartialFileOnError()
    {
        // ReviewV4 No.243 (#189): an unwritten screenshot leaves no empty PNG behind.
        var file = Path.Combine(Path.GetTempPath(), "enclave-shot-" + Guid.NewGuid() + ".png");
        Assert.False(ScreenshotFiles.SaveSafely(file, path => { File.WriteAllText(path, "partial"); throw new IOException("disk full"); }));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void SaveSafelyLetsUnexpectedErrorsThrough()
    {
        var file = Path.Combine(Path.GetTempPath(), "enclave-shot-" + Guid.NewGuid() + ".png");
        Assert.Throws<InvalidOperationException>(() => ScreenshotFiles.SaveSafely(file, _ => throw new InvalidOperationException("bug")));
        Assert.False(File.Exists(file));
    }
}
