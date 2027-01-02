using Webignite.Core.Mac;
using Webignite.Data;

namespace Webignite.Tests;

/// <summary>Where a Mac's one key is kept, with stand-ins for the Keychain. The real one is tried by tools/MacCheck.</summary>
public sealed class MacKeyTests
{
    private byte[]? kept, old;
    private bool broken, readsBroken;
    private int questions;

    private byte[]? Find(bool make) => new MacKey(
        () => broken || readsBroken ? throw new KeychainException(-1) : kept,
        key => broken ? throw new KeychainException(-1) : Keep(ref kept, key),
        () => { questions += old is null ? 0 : 1; return old; },
        key => Keep(ref old, key)).Find(make);

    private static bool Keep(ref byte[]? place, byte[] key)
    {
        if (place is not null)
            return false;
        place = key;
        return true;
    }

    [Fact]
    public void A_new_one_is_made_once_and_found_again_without_a_question()
    {
        Assert.Null(Find(make: false));
        var made = Find(make: true);
        Assert.Equal(32, made!.Length);
        Assert.Equal(made, Find(make: true));
        Assert.Equal((null, 0), (old, questions));
    }

    [Fact]
    public void One_from_before_is_taken_over_and_asked_about_once()
    {
        old = [1, 2, 3];
        Assert.Equal([1, 2, 3], Find(make: false));
        Assert.Equal([1, 2, 3], Find(make: true));
        Assert.Equal([1, 2, 3], kept);
        Assert.Equal(1, questions);
    }

    [Fact]
    public void Where_the_macs_program_does_not_work_the_old_way_goes_on()
    {
        old = [1, 2, 3];
        broken = true;
        Assert.Equal([1, 2, 3], Find(make: true));
        Assert.Null(kept);
    }

    [Fact]
    public void A_key_that_cannot_be_read_now_never_gets_another_beside_it()
    {
        kept = [1, 2, 3];
        readsBroken = true;
        Assert.Throws<KeychainException>(() => Find(make: true));
        Assert.Null(old);
    }

    [Fact]
    public void The_secret_is_typed_into_the_macs_program_and_never_on_its_command_line()
    {
        var asked = new List<(string Line, string? Typed)>();
        var tool = new KeychainTool((arguments, typed) => { asked.Add((string.Join(' ', arguments), typed)); return (0, "AQID\n"); });
        Assert.True(tool.Add("Ignis", "Key 2", [1, 2, 3]));
        Assert.Equal([1, 2, 3], tool.Read("Ignis", "Key 2"));
        Assert.Equal(
            [("-i", "add-generic-password -s \"Ignis\" -a \"Key 2\" -w AQID\n"), ("find-generic-password -s Ignis -a Key 2 -w", null)],
            asked);
    }

    [Theory]
    [InlineData(44, "", null)]
    [InlineData(0, "not a key!", -1)]
    [InlineData(-1, "", -1)]
    [InlineData(36, "", -1)]
    public void Only_a_missing_entry_counts_as_none(int code, string said, int? fails)
    {
        var tool = new KeychainTool((_, _) => (code, said));
        if (fails is null)
            Assert.Null(tool.Read("Ignis", "Key 2"));
        else
            Assert.Throws<KeychainException>(() => tool.Read("Ignis", "Key 2"));
    }

    [Fact]
    public void One_that_is_there_already_is_left_alone() =>
        Assert.False(new KeychainTool((_, _) => (45, "")).Add("Ignis", "Key 2", [1]));
}
