using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ApiPerleRare.Application.Modeles;

/// <summary>
/// Fichier Word d'un modèle de fusion (<c>templates.File</c> : libellé|chemin).
/// Le remplacement n'écrit que ce chemin, déjà sous cp_files.
/// </summary>
public static class FusionTemplateFile
{
	public const int MaxBytes = 8_000_000;

	private static readonly Regex PathPattern = new Regex(
		@"^cp_files/templates_File__\d+\.(docx|doc)$",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

	public static bool TryParse(string stored, out string label, out string relativePath)
	{
		label = null;
		relativePath = null;
		if (string.IsNullOrWhiteSpace(stored))
		{
			return false;
		}
		int pipe = stored.IndexOf('|');
		if (pipe <= 0 || pipe >= stored.Length - 1)
		{
			return false;
		}
		string name = stored.Substring(0, pipe).Trim();
		string path = stored.Substring(pipe + 1).Trim().Replace('\\', '/');
		while (path.StartsWith("/", StringComparison.Ordinal))
		{
			path = path.Substring(1);
		}
		if (name.Length == 0 || name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
		{
			return false;
		}
		if (!PathPattern.IsMatch(path))
		{
			return false;
		}
		label = name;
		relativePath = path;
		return true;
	}

	public static bool TryDecodeWord(string fileContent, string relativePath, out byte[] bytes, out string error)
	{
		bytes = null;
		error = null;
		if (string.IsNullOrWhiteSpace(fileContent))
		{
			error = "Fichier vide";
			return false;
		}
		string compact = fileContent.Trim();
		int comma = compact.IndexOf(',');
		if (compact.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma >= 0)
		{
			compact = compact.Substring(comma + 1);
		}
		compact = compact.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace(" ", string.Empty);
		if (compact.Length > ((MaxBytes + 2) / 3) * 4 + 4)
		{
			error = "Fichier trop volumineux";
			return false;
		}
		try
		{
			bytes = Convert.FromBase64String(compact);
		}
		catch (FormatException)
		{
			error = "Fichier illisible";
			return false;
		}
		if (bytes.Length == 0)
		{
			bytes = null;
			error = "Fichier vide";
			return false;
		}
		if (bytes.Length > MaxBytes)
		{
			bytes = null;
			error = "Fichier trop volumineux";
			return false;
		}
		if (!IsWord(bytes, relativePath))
		{
			bytes = null;
			error = "Le fichier doit être un document Word";
			return false;
		}
		return true;
	}

	public static string ContentType(string relativePath)
	{
		if (relativePath != null && relativePath.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
		{
			return "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
		}
		return "application/msword";
	}

	private static bool IsWord(byte[] bytes, string relativePath)
	{
		bool docx = relativePath != null && relativePath.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);
		if (docx)
		{
			return bytes.Length >= 4
				&& bytes[0] == 0x50
				&& bytes[1] == 0x4B
				&& bytes[2] == 0x03
				&& bytes[3] == 0x04
				&& ContainsAscii(bytes, "word/");
		}
		return bytes.Length >= 8
			&& bytes[0] == 0xD0
			&& bytes[1] == 0xCF
			&& bytes[2] == 0x11
			&& bytes[3] == 0xE0;
	}

	private static bool ContainsAscii(byte[] bytes, string needle)
	{
		byte[] raw = Encoding.ASCII.GetBytes(needle);
		if (raw.Length == 0 || bytes.Length < raw.Length)
		{
			return false;
		}
		for (int i = 0; i <= bytes.Length - raw.Length; i++)
		{
			int j = 0;
			while (j < raw.Length && bytes[i + j] == raw[j])
			{
				j++;
			}
			if (j == raw.Length)
			{
				return true;
			}
		}
		return false;
	}
}
