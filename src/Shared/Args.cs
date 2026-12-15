using System;
using System.Collections.Generic;
using System.Globalization;

namespace Syndicate.Cli;

/// <summary>A command line the user got wrong. The message is meant to be shown as is.</summary>
public sealed class ArgException : Exception
{
    public ArgException(string message) : base(message) { }
}

/// <summary>
/// Minimal command-line parser shared by the server and the tools: positional words, <c>--name value</c>, <c>--name=value</c> and
/// bare <c>--flag</c>. Names listed in <c>flags</c> never take a value, so a positional word may follow them.
/// This file is linked into each executable project, so it must not depend on anything else in the repo.
/// </summary>
public sealed class Args
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    public List<string> Positional { get; } = new();

    public Args(string[] argv, params string[] flags)
    {
        var flagSet = new HashSet<string>(flags, StringComparer.Ordinal);
        for (int i = 0; i < argv.Length; i++)
        {
            string a = argv[i];
            if (!a.StartsWith("--", StringComparison.Ordinal)) { Positional.Add(a); continue; }

            string name = a.Substring(2);
            string? value = null;
            int eq = name.IndexOf('=');
            if (eq >= 0) { value = name.Substring(eq + 1); name = name.Substring(0, eq); }
            else if (!flagSet.Contains(name) && i + 1 < argv.Length && !argv[i + 1].StartsWith("--", StringComparison.Ordinal)) value = argv[++i];
            if (name.Length == 0) throw new ArgException("empty option name");
            _options[name] = value;
        }
    }

    public bool Has(string name) { _used.Add(name); return _options.ContainsKey(name); }

    public string? Get(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var v) ? v : null;
    }

    public string GetString(string name, string fallback)
    {
        string? v = Get(name);
        if (v == null) { RequireValueIfPresent(name); return fallback; }
        return v;
    }

    public int GetInt(string name, int fallback, int min = int.MinValue, int max = int.MaxValue)
    {
        string? text = Get(name);
        if (text == null) { RequireValueIfPresent(name); return fallback; }
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) throw new ArgException("--" + name + " must be a whole number, got '" + text + "'");
        if (v < min || v > max) throw new ArgException("--" + name + " must be between " + min + " and " + max + ", got " + v);
        return v;
    }

    public ulong GetUlong(string name, ulong fallback)
    {
        string? text = Get(name);
        if (text == null) { RequireValueIfPresent(name); return fallback; }
        if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong v)) throw new ArgException("--" + name + " must be a non-negative whole number, got '" + text + "'");
        return v;
    }

    public double GetDouble(string name, double fallback, double min = double.MinValue, double max = double.MaxValue)
    {
        string? text = Get(name);
        if (text == null) { RequireValueIfPresent(name); return fallback; }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) throw new ArgException("--" + name + " must be a number, got '" + text + "'");
        if (v < min || v > max) throw new ArgException("--" + name + " must be between " + min.ToString(CultureInfo.InvariantCulture) + " and " + max.ToString(CultureInfo.InvariantCulture) + ", got " + text);
        return v;
    }

    /// <summary>Parse "WxH" (for example "2x2") into two positive numbers.</summary>
    public (int X, int Y) GetSize(string name, int fallbackX, int fallbackY, int max)
    {
        string? text = Get(name);
        if (text == null) { RequireValueIfPresent(name); return (fallbackX, fallbackY); }
        string[] parts = text.ToLowerInvariant().Split('x');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y)
            || x < 1 || y < 1 || x > max || y > max)
            throw new ArgException("--" + name + " must look like 2x2 with each side 1.." + max + ", got '" + text + "'");
        return (x, y);
    }

    // "--port" with no value is a mistake for options that need one.
    private void RequireValueIfPresent(string name)
    {
        if (_options.TryGetValue(name, out var v) && v == null) throw new ArgException("--" + name + " needs a value");
    }

    /// <summary>Call after reading every option. Fails on any option that was given but never asked for (usually a typo).</summary>
    public void RejectUnused()
    {
        foreach (var name in _options.Keys)
            if (!_used.Contains(name)) throw new ArgException("unknown option --" + name);
    }
}
