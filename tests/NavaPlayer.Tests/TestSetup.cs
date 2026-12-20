using System.IO;
using System.Runtime.CompilerServices;

namespace NavaPlayer.Tests;

internal static class TestSetup
{
    /// <summary>Points Nava's data folder at a throwaway directory before any test touches it,
    /// so the tests never read or write the real settings.</summary>
    [ModuleInitializer]
    internal static void Init()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nava-unit-tests-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("NAVA_TEST", "1");
        Environment.SetEnvironmentVariable("NAVA_TEST_DATA_DIR", dir);
    }
}
