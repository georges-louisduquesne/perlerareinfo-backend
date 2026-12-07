using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace ApiPerleRare.Services;

/// <summary>
/// Prénom + nom : chaque mot est un préfixe de l’un ou de l’autre, dans les deux sens.
/// Un téléphone ou un e-mail reste une seule chaîne, pour ne pas couper « 06 12 34 ».
/// </summary>
public static class SearchNameMatch
{
	public const int MaxTokens = 6;

	private static readonly Regex SplitWords = new Regex("\\s+", RegexOptions.Compiled);

	private static readonly Regex ColumnName = new Regex("^(?:[A-Za-z_][A-Za-z0-9_]*\\.)?[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

	public static bool KeepsWholeFilter(string filter)
	{
		if (string.IsNullOrWhiteSpace(filter))
		{
			return true;
		}
		if (filter.IndexOf('@') >= 0)
		{
			return true;
		}
		bool letter = false;
		int digits = 0;
		foreach (char c in filter)
		{
			if (char.IsLetter(c))
			{
				letter = true;
			}
			else if (char.IsDigit(c))
			{
				digits++;
			}
		}
		return !letter && digits >= 3;
	}

	public static string[] NameTokens(string filter)
	{
		if (string.IsNullOrWhiteSpace(filter) || KeepsWholeFilter(filter))
		{
			return Array.Empty<string>();
		}
		string[] parts = SplitWords.Split(filter.Trim());
		if (parts.Length <= MaxTokens)
		{
			return parts;
		}
		string[] capped = new string[MaxTokens];
		Array.Copy(parts, capped, MaxTokens);
		return capped;
	}

	/// <summary>
	/// Fragment « OR ( … ) » à coller dans le WHERE, ou vide.
	/// Égalité et préfixe seulement : le palier « contient » reste un balayage de la phrase entière.
	/// </summary>
	public static string SqlOrClause(string prenomField, string nomField, string filter, SearchQueryType type)
	{
		if (type == SearchQueryType.Contains || !IsColumn(prenomField) || !IsColumn(nomField))
		{
			return "";
		}
		string[] tokens = NameTokens(filter);
		if (tokens.Length < 2)
		{
			return "";
		}
		string[] each = new string[tokens.Length];
		string[] onPrenom = new string[tokens.Length];
		string[] onNom = new string[tokens.Length];
		for (int i = 0; i < tokens.Length; i++)
		{
			string prenom = prenomField + " like @nt" + i;
			string nom = nomField + " like @nt" + i;
			each[i] = "(" + prenom + " OR " + nom + ")";
			onPrenom[i] = prenom;
			onNom[i] = nom;
		}
		return " OR (" + string.Join(" AND ", each) + " AND (" + string.Join(" OR ", onPrenom) + ") AND (" + string.Join(" OR ", onNom) + "))";
	}

	public static List<KeyValuePair<string, string>> Parameters(string prenomField, string nomField, string filter, SearchQueryType type)
	{
		List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
		if (SqlOrClause(prenomField, nomField, filter, type).Length == 0)
		{
			return list;
		}
		string[] tokens = NameTokens(filter);
		for (int i = 0; i < tokens.Length; i++)
		{
			string value = (type == SearchQueryType.StartsWith) ? (tokens[i] + "%") : tokens[i];
			list.Add(new KeyValuePair<string, string>("@nt" + i, value));
		}
		return list;
	}

	public static string Highlight(string encodedValue, string rawFilter, string htmlFilter, SearchQueryType type)
	{
		if (string.IsNullOrEmpty(encodedValue))
		{
			return encodedValue ?? "";
		}
		string full = HighlightOne(encodedValue, htmlFilter ?? "", type);
		if (!string.Equals(full, encodedValue, StringComparison.Ordinal))
		{
			return full;
		}
		string[] tokens = NameTokens(rawFilter);
		if (tokens.Length < 2)
		{
			return encodedValue;
		}
		List<int[]> ranges = new List<int[]>();
		foreach (string token in tokens)
		{
			string encoded = HttpUtility.HtmlEncode(token);
			if (encoded.Length == 0)
			{
				continue;
			}
			Collect(encodedValue, encoded, type, ranges);
		}
		return ApplyRanges(encodedValue, ranges);
	}

	private static bool IsColumn(string name)
	{
		return !string.IsNullOrEmpty(name) && ColumnName.IsMatch(name);
	}

	private static string HighlightOne(string res, string filter, SearchQueryType type)
	{
		switch (type)
		{
		case SearchQueryType.Equal:
			if (string.Compare(filter, res, ignoreCase: true) == 0)
			{
				return Wrap(res);
			}
			return res;
		case SearchQueryType.StartsWith:
			if (filter.Length > 0 && res.StartsWith(filter, StringComparison.InvariantCultureIgnoreCase))
			{
				return Wrap(res.Substring(0, filter.Length)) + res.Substring(filter.Length);
			}
			return res;
		case SearchQueryType.Contains:
		{
			if (filter.Length == 0)
			{
				return res;
			}
			int pos = 0;
			StringBuilder sb = new StringBuilder();
			while (true)
			{
				int index = res.IndexOf(filter, pos, StringComparison.InvariantCultureIgnoreCase);
				if (index < 0)
				{
					break;
				}
				if (index > pos)
				{
					sb.Append(res, pos, index - pos);
				}
				sb.Append(Wrap(res.Substring(index, filter.Length)));
				pos = index + filter.Length;
			}
			sb.Append(res, pos, res.Length - pos);
			return sb.ToString();
		}
		default:
			return res;
		}
	}

	private static void Collect(string value, string token, SearchQueryType type, List<int[]> ranges)
	{
		if (type == SearchQueryType.Equal)
		{
			if (string.Compare(token, value, ignoreCase: true) == 0)
			{
				ranges.Add(new int[2] { 0, value.Length });
			}
			return;
		}
		if (type == SearchQueryType.StartsWith)
		{
			if (token.Length > 0 && value.StartsWith(token, StringComparison.InvariantCultureIgnoreCase))
			{
				ranges.Add(new int[2] { 0, token.Length });
			}
			return;
		}
		int pos = 0;
		while (token.Length > 0)
		{
			int index = value.IndexOf(token, pos, StringComparison.InvariantCultureIgnoreCase);
			if (index < 0)
			{
				break;
			}
			ranges.Add(new int[2] { index, token.Length });
			pos = index + token.Length;
		}
	}

	private static string ApplyRanges(string text, List<int[]> ranges)
	{
		if (ranges.Count == 0)
		{
			return text;
		}
		ranges.Sort((int[] a, int[] b) => (a[0] != b[0]) ? a[0].CompareTo(b[0]) : b[1].CompareTo(a[1]));
		List<int[]> merged = new List<int[]>();
		foreach (int[] range in ranges)
		{
			if (merged.Count == 0)
			{
				merged.Add(new int[2] { range[0], range[1] });
				continue;
			}
			int[] last = merged[merged.Count - 1];
			int lastEnd = last[0] + last[1];
			int end = range[0] + range[1];
			if (range[0] <= lastEnd)
			{
				if (end > lastEnd)
				{
					last[1] = end - last[0];
				}
				continue;
			}
			merged.Add(new int[2] { range[0], range[1] });
		}
		StringBuilder sb = new StringBuilder();
		int cursor = 0;
		foreach (int[] range in merged)
		{
			if (range[0] > cursor)
			{
				sb.Append(text, cursor, range[0] - cursor);
			}
			sb.Append(Wrap(text.Substring(range[0], range[1])));
			cursor = range[0] + range[1];
		}
		if (cursor < text.Length)
		{
			sb.Append(text, cursor, text.Length - cursor);
		}
		return sb.ToString();
	}

	private static string Wrap(string text)
	{
		return "<span class='hl'>" + text + "</span>";
	}
}
