using KrioPC.Core.Security;

namespace KrioPC.Core.Tests;

public sealed class PasswordHasherTests
{
    [Fact]
    public void CreateHash_Ve_Verify_DogruParolaIleBasariliOlmali()
    {
        var (hash, salt) = PasswordHasher.CreateHash("OkulYonetici2026!");

        Assert.False(string.IsNullOrWhiteSpace(hash));
        Assert.False(string.IsNullOrWhiteSpace(salt));
        Assert.True(PasswordHasher.Verify("OkulYonetici2026!", hash, salt));
    }

    [Fact]
    public void Verify_YanlisParolaIleBasarisizOlmali()
    {
        var (hash, salt) = PasswordHasher.CreateHash("DogruParola123");

        Assert.False(PasswordHasher.Verify("YanlisParola123", hash, salt));
    }

    [Fact]
    public void CreateHash_AyniParolaIcinFarkliTuzUretmeli()
    {
        var first = PasswordHasher.CreateHash("AyniParola99");
        var second = PasswordHasher.CreateHash("AyniParola99");

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Theory]
    [InlineData("", "hash", "salt")]
    [InlineData("parola", "", "salt")]
    [InlineData("parola", "bozuk-base64!!!", "bozuk-salt!!!")]
    public void Verify_GecersizGirdilerdeFalseDonmeli(string password, string hash, string salt)
    {
        Assert.False(PasswordHasher.Verify(password, hash, salt));
    }
}
