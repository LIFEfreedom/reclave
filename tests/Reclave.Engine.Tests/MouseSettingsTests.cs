using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class MouseSettingsTests
{
    [Theory]
    [InlineData("-1", false, 819)]
    [InlineData("0", false, 819)]
    [InlineData("10", false, 3277)]
    [InlineData("20", false, 5734)]
    [InlineData("21", false, 5734)]
    [InlineData("10", true, 3277)]
    [InlineData("NaN", false, 3277)]
    [InlineData("Infinity", false, 3277)]
    [InlineData("10.9", false, 3277)]
    [InlineData("9.1", false, 3277)]
    public void OriginalMouseSettingsChangeOutgoingLookRecords(string sensitivity, bool invert, int expected)
    {
        var directory = Path.Combine(Path.GetTempPath(), "reclave-mouse-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "User.cfg");
            var contents = string.Create(CultureInfo.InvariantCulture,
                $"MOUSESENS={sensitivity}\nCONTROLLER_INVERTYAXIS={(invert ? 1 : 0)}\n");
            File.WriteAllText(path, contents);
            var settings = PresentationSettings.Load(directory);
            var queue = new ControlQueue();
            var input = new ControlInput(queue) { MouseSpeedX = settings.MouseSpeedX, MouseSpeedY = settings.MouseSpeedY };
            input.Look(100, 100);
            input.Update(1);
            var look = Assert.Single(Enumerable.Range(0, queue.Count).Select(index => queue[index]), record => record.Type == ControlType.Look);
            Assert.Equal(0, look.Int16(0));
            Assert.Equal(invert ? expected : -expected, look.Int16(2));
            Assert.Equal(expected, look.Int16(4));
            Assert.Equal(contents, File.ReadAllText(path));
        }
        finally { Directory.Delete(directory, true); }
    }
}
