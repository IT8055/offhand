using Offhand.Win;
using Xunit;

namespace Offhand.Tests;

public class KeyChordTests
{
    static List<KeyChord> Parse(string text)
    {
        Assert.True(KeyChord.TryParse(text, out var chords, out var error), $"{text}: {error}");
        return chords;
    }

    [Theory]
    [InlineData("Ctrl+Shift+F5", 2, 0x74)]
    [InlineData("ctrl + alt + Delete", 2, 0x2E)]
    [InlineData("Win+Left", 1, 0x25)]
    [InlineData("Num7", 0, 0x67)]
    [InlineData("F24", 0, 0x87)]
    public void Reads_modifiers_and_named_keys(string text, int modifiers, int key)
    {
        var chord = Assert.Single(Parse(text));
        Assert.Equal(modifiers, chord.Modifiers.Count);
        Assert.Equal(key, chord.Key);
    }

    [Theory]
    [InlineData("Ctrl+K, Ctrl+S", 2)]
    [InlineData("G, X, 1", 3)]
    [InlineData("Ctrl+,", 1)]
    [InlineData("Ctrl+Comma", 1)]
    [InlineData(",", 1)]
    [InlineData("Ctrl++", 1)]
    [InlineData("Ctrl+Plus, Ctrl+Minus", 2)]
    public void Tells_a_comma_key_from_the_next_press(string text, int presses) => Assert.Equal(presses, Parse(text).Count);

    [Fact]
    public void Allows_modifiers_alone()
    {
        var chord = Assert.Single(Parse("Ctrl+Shift"));
        Assert.Equal(2, chord.Modifiers.Count);
        Assert.Equal(0, chord.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Ctrl+Banana")]
    public void Explains_what_is_wrong(string? text)
    {
        Assert.False(KeyChord.TryParse(text, out _, out var error));
        Assert.NotEmpty(error);
    }
}
