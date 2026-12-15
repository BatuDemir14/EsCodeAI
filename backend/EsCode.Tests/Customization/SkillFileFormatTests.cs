using EsCode.Application.Services.Customization;

namespace EsCode.Tests.Customization;

/// <summary>SKILL.md front matter (name, command, description) and the workspace loader's choice of slash command.</summary>
public sealed class SkillFileFormatTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"escode-skills-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private void Write(string relative, string text)
    {
        var full = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text, new System.Text.UTF8Encoding(false));
    }

    [Fact]
    public void Compose_WritesCommandOnlyWhenItDiffersFromTheName_AndParseReadsItBack()
    {
        var both = SkillFileFormat.Compose("React Native Test", "rn-test", "Tests RN.", "Steps");
        var same = SkillFileFormat.Compose("rn-test", "rn-test", "Tests RN.", "Steps");

        Assert.Equal("---\nname: React Native Test\ncommand: rn-test\ndescription: Tests RN.\n---\n\nSteps\n", both);
        Assert.DoesNotContain("command:", same, StringComparison.Ordinal);
        Assert.Equal(("React Native Test", "Tests RN.", "rn-test", "Steps"), SkillFileFormat.ParseAll(both));
        Assert.Equal((null, null, null, "Just a body"), SkillFileFormat.ParseAll("Just a body"));
    }

    [Fact]
    public async Task Loader_UsesTheCommandKey_ElseTheFolderName()
    {
        Write(".escode/skills/react-native-test/SKILL.md", "---\nname: React Native Test\ncommand: rn-test\n---\nA");
        Write(".escode/skills/legacy/SKILL.md", "---\nname: Legacy Skill\ndescription: Old file.\n---\nB");
        Write(".escode/skills/bad/SKILL.md", "---\ncommand: Not Valid!\n---\nC");

        var skills = await WorkspaceSkillLoader.LoadAsync(_root, new HashSet<string>());

        var rn = Assert.Single(skills, s => s.SlashCommand == "rn-test");
        Assert.Equal("React Native Test", rn.Name);
        Assert.Equal(".escode/skills/react-native-test/SKILL.md", rn.FilePath);
        Assert.Equal("Legacy Skill", Assert.Single(skills, s => s.SlashCommand == "legacy").Name);
        Assert.Single(skills, s => s.SlashCommand == "bad");
    }

    [Theory]
    [InlineData("React Native Test", "react-native-test")]
    [InlineData("Çalışma Özeti İşle", "calisma-ozeti-isle")]
    [InlineData("  ** ", "")]
    public void CommandFromDisplayName_FoldsToTheNameRule(string display, string expected) =>
        Assert.Equal(expected, CustomizationPaths.CommandFromDisplayName(display));
}
