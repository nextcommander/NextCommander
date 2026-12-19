using NextCommander.Platform.Encryption;

namespace NextCommander.Tests.Shared;

/// <summary>
/// A stand-in for age, age-keygen and gpg (the encryption tests): "encrypts" by writing a header with the recipients or
/// the password before the contents, and checks the key or password when decrypting, with the real programs' messages.
/// </summary>
internal sealed class FakeCryptoPrograms : ICryptoPrograms
{
    public const string PublicKey = "age1fakepublickeyfakepublickeyfakepublickeyfakepublickeyfake00";
    public const string SecretKey = "AGE-SECRET-KEY-1FAKESECRET";

    public List<(string Program, List<string> Arguments, string? Input)> Calls { get; } = [];

    public bool HasGpg { get; set; } = true;

    public bool HasAge { get; set; } = true;

    public string? Find(string program) => program switch
    {
        "age" or "age-keygen" when HasAge => "/fake/" + program,
        "gpg" when HasGpg => "/fake/gpg",
        _ => null,
    };

    public Task<(int ExitCode, string Output, string Error)> RunAsync(string program, IReadOnlyList<string> arguments, string? input, CancellationToken cancellationToken)
    {
        Calls.Add((program, [.. arguments], input));
        var args = arguments.ToList();
        string Arg(string name) => args[args.IndexOf(name) + 1];
        switch (Path.GetFileName(program))
        {
            case "age-keygen" when args.Count == 0:
                return Done($"# created: 2026-12-19T10:00:00Z\n# public key: {PublicKey}\n{SecretKey}\n");
            case "age-keygen":
                return Done(input?.Contains(SecretKey, StringComparison.Ordinal) == true ? PublicKey + "\n" : null, "age-keygen: error: no identity");
            case "age" when args.Contains("-d"):
            {
                var text = File.ReadAllText(args[^1]);
                var header = text[..text.IndexOf('\n', StringComparison.Ordinal)];
                if (input?.Contains(SecretKey, StringComparison.Ordinal) != true || !header.Contains(PublicKey, StringComparison.Ordinal))
                {
                    return Fail("age: error: no identity matched any of the recipients");
                }
                File.WriteAllText(Arg("-o"), text[(header.Length + 1)..]);
                return Done(string.Empty);
            }
            case "age":
            {
                var recipients = args.Select((a, i) => (a, i)).Where(p => p.a == "-r").Select(p => args[p.i + 1]);
                File.WriteAllText(Arg("-o"), "AGE:" + string.Join(' ', recipients) + "\n" + File.ReadAllText(args[^1]));
                return Done(string.Empty);
            }
            case "gpg" when args.Contains("--list-packets"):
                return Done(File.ReadAllText(args[^1]).StartsWith("GPG:", StringComparison.Ordinal) ? ":symkey enc packet: version 4, cipher 9\n" : ":pubkey enc packet:\n");
            case "gpg" when args.Contains("--symmetric"):
                File.WriteAllText(Arg("--output"), "GPG:" + input!.TrimEnd('\n') + "\n" + File.ReadAllText(args[^1]));
                return Done(string.Empty);
            case "gpg" when args.Contains("--decrypt"):
            {
                var text = File.ReadAllText(args[^1]);
                var header = text[..text.IndexOf('\n', StringComparison.Ordinal)];
                if (header != "GPG:" + input?.TrimEnd('\n'))
                {
                    return Fail("gpg: decryption failed: Bad session key");
                }
                File.WriteAllText(Arg("--output"), text[(header.Length + 1)..]);
                return Done(string.Empty);
            }
        }
        return Fail("unknown call");
    }

    private static Task<(int, string, string)> Done(string? output, string error = "") =>
        Task.FromResult(output is null ? (1, string.Empty, error) : (0, output, string.Empty));

    private static Task<(int, string, string)> Fail(string error) => Task.FromResult((1, string.Empty, error));
}
