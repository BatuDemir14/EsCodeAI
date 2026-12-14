using System.Text.RegularExpressions;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Commands;

/// <summary>
/// Parses a custom command file: optional front matter between two <c>---</c> lines with <c>description</c>,
/// <c>mode</c> and <c>model</c> (other keys are ignored and never honoured: a command file cannot grant tools or
/// change permissions), then the prompt body. A broken file is rejected with a reason, never half-loaded.
/// </summary>
public static class SlashCommandFileParser
{
    public const int MaxDescriptionLength = 200;
    public const int MaxSettingLength = 100;

    private static readonly Regex FrontMatterLine = new(
        @"^(?<key>[A-Za-z][A-Za-z0-9_-]*)\s*:\s*(?<value>.*)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex SettingValue = new(
        @"^[A-Za-z0-9._:/@+-]+$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static bool TryParse(string name, string text, string source, out SlashCommand? command, out string? error)
    {
        command = null;
        var lines = (text ?? string.Empty).TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        string? description = null, mode = null, model = null;
        int bodyStart = 0;
        if (lines.Length > 0 && lines[0].TrimEnd() == "---")
        {
            int close = Array.FindIndex(lines, 1, l => l.TrimEnd() == "---");
            if (close < 0)
            {
                error = "Ön bilgi kapanmamış: ikinci '---' satırı yok.";
                return false;
            }

            for (int i = 1; i < close; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var match = FrontMatterLine.Match(line);
                if (!match.Success)
                {
                    error = $"Ön bilgi satırı okunamadı ({i + 1}. satır): 'anahtar: değer' biçiminde olmalı.";
                    return false;
                }

                var value = Unquote(match.Groups["value"].Value.Trim());
                switch (match.Groups["key"].Value.ToLowerInvariant())
                {
                    case "description":
                        description = value;
                        break;
                    case "mode":
                        mode = value;
                        break;
                    case "model":
                        model = value;
                        break;
                }
            }
            bodyStart = close + 1;
        }

        var body = string.Join('\n', lines.Skip(bodyStart)).Trim();
        if (body.Length == 0)
        {
            error = "Komut metni boş.";
            return false;
        }
        if (!TryCheckSetting("mode", ref mode, out error) || !TryCheckSetting("model", ref model, out error))
        {
            return false;
        }

        description = string.IsNullOrWhiteSpace(description) ? FirstLine(body) : description.Trim();
        if (description.Length > MaxDescriptionLength)
        {
            description = description[..MaxDescriptionLength].TrimEnd() + "…";
        }

        command = new SlashCommand(name, description, source, mode, model, body);
        error = null;
        return true;
    }

    private static bool TryCheckSetting(string key, ref string? value, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            value = null;
            return true;
        }
        if (value.Length > MaxSettingLength || !SettingValue.IsMatch(value))
        {
            error = $"Ön bilgideki '{key}' değeri geçersiz.";
            return false;
        }
        return true;
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\'')
            ? value[1..^1].Trim()
            : value;

    private static string FirstLine(string body)
    {
        var first = body.Split('\n').Select(l => l.Trim().TrimStart('#').Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
        return first.Length > 120 ? first[..120].TrimEnd() + "…" : first;
    }
}
