using System;

namespace ApiPerleRare.Application.Files;

/// <summary>
/// Mandats, questionnaires et contrats : le chemin ne se télécharge que s'il est
/// porté par un contact lisible. Un autre fichier (logo, pièce conseiller) reste
/// téléchargeable tant qu'aucun contact ou mail illisible ne le référence.
/// </summary>
public static class ContactFileAccess
{
	public static string Normalize(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return "";
		}
		string text = path.Trim().Replace('\\', '/');
		int hash = text.IndexOf('#');
		if (hash >= 0)
		{
			text = text.Substring(0, hash);
		}
		int pipe = text.LastIndexOf('|');
		if (pipe >= 0)
		{
			text = text.Substring(pipe + 1).Trim();
		}
		if (text.Contains("://", StringComparison.Ordinal))
		{
			if (Uri.TryCreate(text, UriKind.Absolute, out Uri uri))
			{
				text = uri.AbsolutePath;
			}
		}
		text = text.Trim().TrimStart('/');
		if (text.Contains("..", StringComparison.Ordinal))
		{
			return "";
		}
		return text;
	}

	public static string Leaf(string normalized)
	{
		if (string.IsNullOrEmpty(normalized))
		{
			return "";
		}
		int slash = normalized.LastIndexOf('/');
		return slash < 0 ? normalized : normalized.Substring(slash + 1);
	}

	public static bool IsClientDossier(string normalized)
	{
		if (string.IsNullOrEmpty(normalized))
		{
			return false;
		}
		string lower = normalized.ToLowerInvariant();
		return lower.StartsWith("mandats/", StringComparison.Ordinal)
			|| lower.StartsWith("questionnaires/", StringComparison.Ordinal)
			|| lower.StartsWith("contrats/", StringComparison.Ordinal);
	}

	public static bool FieldStores(string stored, string normalizedPath)
	{
		if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(normalizedPath))
		{
			return false;
		}
		return string.Equals(Normalize(stored), normalizedPath, StringComparison.OrdinalIgnoreCase);
	}

	public static bool Allows(string normalizedPath, bool applyFilter, bool anyOwner, bool everyOwnerReadable)
	{
		if (string.IsNullOrEmpty(normalizedPath))
		{
			return false;
		}
		if (!applyFilter)
		{
			return true;
		}
		if (!anyOwner)
		{
			return !IsClientDossier(normalizedPath);
		}
		return everyOwnerReadable;
	}
}
