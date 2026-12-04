using System.Runtime.CompilerServices;

namespace soft.square.net.WebApi.Modules.Site.UnitTests;

/// <summary>
/// Golden files: a page compared with <c>Golden/{name}.html</c> beside the tests' sources, one tag per line so a change
/// reads well in a diff. Set <c>UPDATE_GOLDEN=1</c> to write them again (then read the diff before committing).
/// </summary>
public static class Golden
{
    public static void Match(string name, string html, [CallerFilePath] string caller = "")
    {
        var folder = Path.Combine(Directory(caller), "Golden");
        var file = Path.Combine(folder, name + ".html");
        var actual = Lines(html);
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            System.IO.Directory.CreateDirectory(folder);
            File.WriteAllText(file, actual);
            return;
        }
        File.Exists(file).ShouldBeTrue($"No golden file {file}: run the tests with UPDATE_GOLDEN=1 to write it.");
        actual.ShouldBe(File.ReadAllText(file).ReplaceLineEndings("\n"), $"{name}.html changed; run with UPDATE_GOLDEN=1 to accept it.");
    }

    /// <summary>The test project's folder: the caller is somewhere under it.</summary>
    private static string Directory(string caller)
    {
        for (var dir = Path.GetDirectoryName(caller); dir is not null; dir = Path.GetDirectoryName(dir))
            if (File.Exists(Path.Combine(dir, "WebApi.Modules.Site.UnitTests.csproj"))) return dir;
        throw new InvalidOperationException("The unit tests' project folder was not found.");
    }

    private static string Lines(string html) => html.Replace("><", ">\n<", StringComparison.Ordinal) + "\n";
}
