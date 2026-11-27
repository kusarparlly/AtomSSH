using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AtomSSH.Core.Hosts;
using AtomSSH.Core.ImportExport;
using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;

namespace AtomSSH.Infrastructure.ImportExport;

public sealed class OpenSshReader : IOpenSshReader
{
    private sealed record Block(string[] Patterns, List<(string Key, string Value)> Options);
    public OpenSshPreview Parse(string content, bool knownHosts, IReadOnlyList<SshEndpoint> knownEndpoints)
    {
        OpenSshPreview result = new([], [], []);
        if (knownHosts) ParseKeys(content, knownEndpoints, result);
        else ParseConfig(content, result);
        return result;
    }

    private static void ParseConfig(string content, OpenSshPreview result)
    {
        Block current = new(["*"], []);
        List<Block> blocks = [current];
        var aliases = new List<string>();
        foreach (var raw in content.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = Regex.Matches(line, """(?:"([^"]*)"|'([^']*)'|([^\s=#]+)|(#.*$))""").TakeWhile(m => !m.Groups[4].Success).Select(m =>
                m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).ToArray();
            if (parts.Length < 2) continue;
            var key = parts[0].ToLowerInvariant();
            if (key == "host")
            {
                var pats = parts.Skip(1).TakeWhile(p => !p.StartsWith('#')).ToArray();
                current = new(pats, []); blocks.Add(current);
                aliases.AddRange(pats.Where(p => p.IndexOfAny(['*', '?', '!']) < 0));
            }
            else if (key == "match") { current = new([], []); blocks.Add(current); result.Skipped.Add("Match " + parts[1]); }
            else if (key == "include") result.Skipped.Add("Include " + parts[1]);
            else current.Options.Add((key, parts[1]));
        }
        foreach (var alias in aliases.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var options = new Dictionary<string, string>();
            foreach (var block in blocks)
            {
                bool Matches(string pattern) => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, alias, true);
                if (!block.Patterns.Any(p => !p.StartsWith('!') && Matches(p)) || block.Patterns.Any(p => p.StartsWith('!') && Matches(p[1..]))) continue;
                foreach (var (key, value) in block.Options) options.TryAdd(key, value);
            }
            if (options.ContainsKey("proxycommand") || !int.TryParse(options.GetValueOrDefault("port", "22"), out var port) || port is < 1 or > 65535)
            { result.Skipped.Add(alias); continue; }
            var address = options.GetValueOrDefault("hostname", alias).Replace("%h", alias, StringComparison.Ordinal);
            result.Hosts.Add(new(alias, address, port, options.GetValueOrDefault("user", Environment.UserName), options.GetValueOrDefault("identityfile"), options.GetValueOrDefault("proxyjump")));
        }
    }

    private static void ParseKeys(string content, IReadOnlyList<SshEndpoint> endpoints, OpenSshPreview result)
    {
        int line = 0;
        foreach (var raw in content.Split('\n'))
        {
            line++;
            var text = raw.Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            try
            {
                if (parts.Length < 3 || parts[0].StartsWith('@')) { result.Skipped.Add($"known_hosts #{line}"); continue; }
                var blob = Convert.FromBase64String(parts[2]);
                if (blob.Length < 5 || BinaryPrimitives.ReadInt32BigEndian(blob) != Encoding.ASCII.GetByteCount(parts[1])
                    || !blob.AsSpan(4).StartsWith(Encoding.ASCII.GetBytes(parts[1]))) throw new FormatException();
                var fingerprint = new HostKeyFingerprint("SHA256", Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('='));
                foreach (var name in parts[0].Split(','))
                {
                    if (name.StartsWith("|1|"))
                    {
                        var fields = name.Split('|');
                        if (fields.Length != 4) throw new FormatException();
                        var salt = Convert.FromBase64String(fields[2]); var expected = Convert.FromBase64String(fields[3]);
                        bool matched = false;
                        foreach (var endpoint in endpoints.Distinct())
                        {
                            var canonical = endpoint.Port == 22 ? endpoint.Host.Value : $"[{endpoint.Host.Value}]:{endpoint.Port}";
                            if (!CryptographicOperations.FixedTimeEquals(expected, HMACSHA1.HashData(salt, Encoding.UTF8.GetBytes(canonical)))) continue;
                            result.Keys.Add(new(endpoint, parts[1], fingerprint)); matched = true;
                        }
                        if (!matched) result.Skipped.Add($"known_hosts #{line} · hashed");
                    }
                    else
                    {
                        var match = Regex.Match(name, @"^\[(.+)\]:(\d+)$");
                        var host = match.Success ? match.Groups[1].Value : name;
                        var port = match.Success ? int.Parse(match.Groups[2].Value) : 22;
                        if (port is < 1 or > 65535 || host.IndexOfAny(['[', ']', '*', '?', '!', '|']) >= 0) throw new FormatException();
                        result.Keys.Add(new(new(new HostName(host), port), parts[1], fingerprint));
                    }
                }
            }
            catch (Exception e) when (e is FormatException or ArgumentException or OverflowException) { result.Skipped.Add($"known_hosts #{line}"); }
        }
    }
}
