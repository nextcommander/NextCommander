using System.Security.Cryptography;
using System.Text;
using NextCommander.Core.Vault;

namespace NextCommander.Core.Tests.Vault;

public sealed class VaultCryptoTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", string.Empty, StringComparison.Ordinal));

    [Fact]
    public void Scrypt_matches_rfc7914_with_an_empty_password()
    {
        var key = Scrypt.DeriveKey([], [], 16, 1, 1, 64);
        Assert.Equal(Hex(
            "77d6576238657b203b19ca42c18a0497f16b4844e3074ae8dfdffa3fede21442"
            + "fcd0069ded0948f8326a753a0fc81f17e8d3e0fb2e0d3628cf35e20c38d18906"), key);
    }

    [Fact]
    public void Scrypt_matches_rfc7914_with_password_and_salt()
    {
        var key = Scrypt.DeriveKey(Encoding.ASCII.GetBytes("password"), Encoding.ASCII.GetBytes("NaCl"), 1024, 8, 16, 64);
        Assert.Equal(Hex(
            "fdbabe1c9d3472007856e7190d01e9fe7c6ad7cbc8237830e77376634b373162"
            + "2eaf30d92e22a3886ff109279d9830dac727afb94a83ee6d8360cbdfa2cc0640"), key);
    }

    [Fact]
    public void Key_wrap_matches_rfc3394()
    {
        // 4.1: 128-bit data with a 128-bit KEK
        var kek = Hex("000102030405060708090A0B0C0D0E0F");
        var data = Hex("00112233445566778899AABBCCDDEEFF");
        var wrapped = AesKeyWrap.Wrap(kek, data);
        Assert.Equal(Hex("1FA68B0A8112B447 AEF34BD8FB5A7B82 9D3E862371D2CFE5"), wrapped);
        Assert.Equal(data, AesKeyWrap.Unwrap(kek, wrapped));

        // 4.6: 256-bit data with a 256-bit KEK (as Cryptomator uses it)
        var kek256 = Hex("000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F");
        var data256 = Hex("00112233445566778899AABBCCDDEEFF000102030405060708090A0B0C0D0E0F");
        var wrapped256 = AesKeyWrap.Wrap(kek256, data256);
        Assert.Equal(Hex("28C9F404C4B810F4 CBCCB35CFB87F826 3F5786E2D80ED326 CBC7F0E71A99F43B FB988B9B7A02DD21"), wrapped256);
        Assert.Equal(data256, AesKeyWrap.Unwrap(kek256, wrapped256));
    }

    [Fact]
    public void Key_unwrap_with_another_key_fails()
    {
        var wrapped = AesKeyWrap.Wrap(new byte[32], new byte[32]);
        var other = new byte[32];
        other[0] = 1;
        Assert.ThrowsAny<CryptographicException>(() => AesKeyWrap.Unwrap(other, wrapped));
    }

    [Fact]
    public void Aes_siv_matches_rfc5297_a1()
    {
        var key = Hex("fffefdfc fbfaf9f8 f7f6f5f4 f3f2f1f0 f0f1f2f3 f4f5f6f7 f8f9fafb fcfdfeff");
        var ad = Hex("10111213 14151617 18191a1b 1c1d1e1f 20212223 24252627");
        var plaintext = Hex("11223344 55667788 99aabbcc ddee");
        var output = AesSiv.EncryptWithKey(key, plaintext, ad);
        Assert.Equal(Hex("85632d07 c6e8f37f 950acd32 0a2ecc93 40c02b96 90c4dc04 daef7f6a fe5c"), output);
        Assert.Equal(plaintext, AesSiv.DecryptWithKey(key, output, ad));
        // the same with the halves passed apart (Cryptomator's order: MAC key for S2V, the other for CTR)
        Assert.Equal(output, AesSiv.Encrypt(key.AsSpan(0, 16), key.AsSpan(16), plaintext, ad));
    }

    [Fact]
    public void Aes_siv_refuses_changed_data()
    {
        var key = RandomNumberGenerator.GetBytes(64);
        var output = AesSiv.EncryptWithKey(key, Encoding.UTF8.GetBytes("a name that is longer than a block"), Encoding.UTF8.GetBytes("dir"));
        Assert.ThrowsAny<CryptographicException>(() => AesSiv.DecryptWithKey(key, output, Encoding.UTF8.GetBytes("other")));
        output[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => AesSiv.DecryptWithKey(key, output, Encoding.UTF8.GetBytes("dir")));
    }

    [Fact]
    public void Masterkey_file_opens_with_its_password_only()
    {
        using var key = Masterkey.Generate();
        var file = key.ToFile("secret", scryptCost: 1024);
        using (var opened = Masterkey.FromFile(file, "secret"))
        {
            Assert.Equal(key.EncKey.ToArray(), opened.EncKey.ToArray());
            Assert.Equal(key.MacKey.ToArray(), opened.MacKey.ToArray());
        }
        Assert.Throws<VaultPasswordException>(() => Masterkey.FromFile(file, "wrong"));
        var json = Encoding.UTF8.GetString(file);
        Assert.Contains("\"version\": 999", json, StringComparison.Ordinal);
        Assert.Contains("\"scryptBlockSize\": 8", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Vault_config_is_a_signed_jwt_of_format_8()
    {
        using var key = Masterkey.Generate();
        var token = VaultConfig.Create(key);
        var config = VaultConfig.Parse(token);
        config.CheckSupported();
        config.Verify(key);
        Assert.Equal(8, config.Format);
        Assert.Equal("SIV_GCM", config.CipherCombo);
        Assert.Equal(220, config.ShorteningThreshold);
        Assert.Equal("masterkey.cryptomator", config.MasterkeyFileName);

        using var other = Masterkey.Generate();
        Assert.Throws<InvalidDataException>(() => config.Verify(other));
    }

    [Fact]
    public void Names_and_folders_are_encrypted_as_the_format_says()
    {
        using var cryptor = new VaultCryptor(Masterkey.Generate());
        var name = cryptor.EncryptName("Rapor.pdf", string.Empty);
        Assert.EndsWith(".c9r", name, StringComparison.Ordinal);
        Assert.Equal(name, cryptor.EncryptName("Rapor.pdf", string.Empty)); // deterministic
        Assert.NotEqual(name, cryptor.EncryptName("Rapor.pdf", "another-dir"));
        Assert.Equal("Rapor.pdf", cryptor.DecryptName(name[..^4], string.Empty));
        // NFD input is stored as NFC
        Assert.Equal(cryptor.EncryptName("\u00e7", string.Empty), cryptor.EncryptName("c\u0327", string.Empty));

        var (group, rest) = cryptor.DirectoryPath(string.Empty);
        Assert.Equal(2, group.Length);
        Assert.Equal(30, rest.Length);
        Assert.Matches("^[A-Z2-7]+$", group + rest);

        Assert.EndsWith("=.c9s", VaultCryptor.ShortenedName(new string('x', 300) + ".c9r"), StringComparison.Ordinal);
    }

    [Fact]
    public void Base32_matches_rfc4648()
    {
        Assert.Equal("MZXW6YTBOI", VaultCryptor.Base32(Encoding.ASCII.GetBytes("foobar")));
        Assert.Equal("MY", VaultCryptor.Base32(Encoding.ASCII.GetBytes("f")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(32768)]
    [InlineData(32769)]
    [InlineData(100_000)]
    public void Sizes_convert_both_ways(long cleartext) =>
        Assert.Equal(cleartext, VaultCryptor.CleartextSize(VaultCryptor.CiphertextSize(cleartext)));

    [Fact]
    public async Task Contents_round_trip_and_seek()
    {
        using var cryptor = new VaultCryptor(Masterkey.Generate());
        var data = RandomNumberGenerator.GetBytes(100_000);
        var stored = new MemoryStream();
        await using (var writer = new EncryptingStream(cryptor, new KeepOpenStream(stored)))
        {
            await writer.WriteAsync(data.AsMemory(0, 1000));
            await writer.WriteAsync(data.AsMemory(1000));
        }
        Assert.Equal(VaultCryptor.CiphertextSize(data.Length), stored.Length);

        stored.Position = 0;
        await using var reader = await DecryptingStream.OpenAsync(cryptor, stored, stored.Length, CancellationToken.None);
        Assert.Equal(data.Length, reader.Length);
        reader.Position = 50_000;
        var middle = new byte[20_000];
        await reader.ReadExactlyAsync(middle);
        Assert.Equal(data.AsSpan(50_000, 20_000).ToArray(), middle);
        reader.Position = 0;
        var all = new MemoryStream();
        await reader.CopyToAsync(all);
        Assert.Equal(data, all.ToArray());
    }

    [Fact]
    public async Task A_changed_chunk_is_refused()
    {
        using var cryptor = new VaultCryptor(Masterkey.Generate());
        var stored = new MemoryStream();
        await using (var writer = new EncryptingStream(cryptor, new KeepOpenStream(stored)))
        {
            await writer.WriteAsync(new byte[100]);
        }
        var bytes = stored.ToArray();
        bytes[^20] ^= 1;
        await using var reader = await DecryptingStream.OpenAsync(cryptor, new MemoryStream(bytes), bytes.Length, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadExactlyAsync(new byte[10]));
    }

    /// <summary>A stream whose closing leaves the stream under it open.</summary>
    private sealed class KeepOpenStream(Stream inner) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);
    }
}
