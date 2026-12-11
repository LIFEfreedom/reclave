using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class RemakeStringsTests
{
    [Theory]
    [InlineData(@"Registry\StringTable_Rus.txt", RemakeStrings.Russian)]
    [InlineData(@"Registry\StringTable_ger.txt", RemakeStrings.German)]
    [InlineData(@"Registry\StringTable_Eng.txt", RemakeStrings.English)]
    [InlineData("Other.txt", RemakeStrings.English)]
    public void TheEditionsTableNamesTheLanguage(string table, string language) =>
        Assert.Equal(language, RemakeStrings.LanguageOf(table));

    [Fact]
    public void RemakeKeysFollowTheEditionsLanguageAndTheGameTableWins()
    {
        Assert.Equal("Мультиплеер", new TextLocalization([]).Format("§LREMAKE_MULTIPLAYER"));
        Assert.Equal("Multiplayer", new TextLocalization([], cp1251: false).Format("§LREMAKE_MULTIPLAYER"));
        Assert.Equal("Mehrspieler", new TextLocalization([], cp1251: false, RemakeStrings.German).Format("§LREMAKE_MULTIPLAYER"));
        Assert.Equal("Own", new TextLocalization([new("REMAKE_MULTIPLAYER", "Own")], cp1251: false).Format("§LREMAKE_MULTIPLAYER"));
        Assert.Equal("Connection failed: refused", new TextLocalization([], cp1251: false).Format("§LREMAKE_CONNECTFAILED", "refused"));
        Assert.Equal("MENU_NOSUCHKEY", new TextLocalization([], cp1251: false).Format("§LMENU_NOSUCHKEY"));
    }

    // Шрифт английского и немецкого изданий без кириллицы: такой текст вышел бы пустым.
    [Fact]
    public void EveryKeyHasAllLanguagesAndOnlyRussianIsCyrillic()
    {
        foreach (var key in RemakeStrings.Keys)
        {
            Assert.StartsWith("REMAKE_", key, StringComparison.Ordinal);
            foreach (var language in new[] { RemakeStrings.English, RemakeStrings.German })
            {
                var text = RemakeStrings.Find(language, key);
                Assert.False(string.IsNullOrEmpty(text), key);
                Assert.DoesNotContain(text!, c => c is >= 'Ѐ' and <= 'ӿ');
            }
            Assert.False(string.IsNullOrEmpty(RemakeStrings.Find(RemakeStrings.Russian, key)), key);
        }
    }

    // ReviewV10 I-2: the menu showed the Russian text of an exception, an empty line in the English font.
    [Fact]
    public void AnErrorReachesTheScreenInTheEditionsLanguage()
    {
        var english = new TextLocalization([], cp1251: false); var russian = new TextLocalization([]);
        var known = new RemakeException("REMAKE_PORTFAILED", "28000");
        Assert.Equal("Cannot open UDP port 28000: it may be in use.", english.Reason(known));
        Assert.Equal("Не удалось открыть UDP-порт 28000: возможно, он занят.", russian.Reason(known));
        Assert.Equal(known.Message, russian.Reason(known));
        Assert.Equal("the reason is in the log", english.Reason(new InvalidDataException("Неверный уровень сохранения.")));
        Assert.Equal("Неверный уровень сохранения.", russian.Reason(new InvalidDataException("Неверный уровень сохранения.")));
        Assert.Equal("Access denied.", english.Reason(new IOException("Access denied.")));
    }

    // The same rule over the host's sources: neither a Russian literal nor a bare message goes to the screen.
    [Fact]
    public void TheHostShowsNoTextOutsideTheTable()
    {
        var host = Path.Combine(RuleTests.RepositoryRoot(), "src", "Reclave.Desktop");
        var shown = Directory.EnumerateFiles(host, "*.cs").SelectMany(File.ReadLines)
            .Where(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"(\.Error|_movieError) = (""|\w+\.Message)(?!"")")).ToArray();
        Assert.Empty(shown);
    }

    [Fact]
    public void ServerSendsKeysWithInlineParametersNotText()
    {
        var english = new TextLocalization([], cp1251: false);
        Assert.Equal("Challenge unavailable.|The game data has no enemy 'orc_l1' (wave 3).",
            english.Format("§LREMAKE_SURVIVALNOENEMY§p0orc_l1§p13§pq"));
        Assert.Equal("Could not save the campaign. Try again.", english.Format("§LREMAKE_SAVEFAILED"));
        Assert.Equal("Игрок 2", new TextLocalization([]).Format("§LREMAKE_PLAYERN", "2"));
    }
}
