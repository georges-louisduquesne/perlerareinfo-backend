using System.Globalization;
using System.Text.RegularExpressions;

namespace ApiPerleRare.Helpers;

/// <summary>
/// Caps the MySqlConnector pool. Each API process otherwise keeps up to 100
/// server connections. The three live processes must stay under max_connections.
/// </summary>
internal readonly struct DbPoolSplit
{
	public DbPoolSplit(string shared, string search)
	{
		Shared = shared;
		Search = search;
	}

	public string Shared { get; }

	public string Search { get; }
}

internal static class DbConnectionPool
{
	/// <summary>Connexions gardées pour le moteur de recherche, hors du pool de l'accueil.</summary>
	internal const int SearchPoolReserve = 2;

	internal static string Apply(string connectionString, string maxPool, string idleSeconds)
	{
		if (string.IsNullOrEmpty(connectionString))
		{
			return connectionString;
		}
		connectionString = Set(connectionString, "Maximum Pool Size", maxPool);
		return Set(connectionString, "Connection Idle Timeout", idleSeconds);
	}

	/// <summary>
	/// Coupe <paramref name="reserve"/> connexions du plafond configuré.
	/// Le total (accueil + recherche) ne dépasse pas ce plafond.
	/// Un plafond trop petit n'est pas coupé : les deux voies partagent le même pool.
	/// </summary>
	internal static DbPoolSplit SplitSearchReserve(string connectionString, int reserve = SearchPoolReserve)
	{
		if (string.IsNullOrEmpty(connectionString) || reserve < 1)
		{
			return new DbPoolSplit(connectionString, connectionString);
		}
		int max = ReadMaxPool(connectionString);
		if (max < reserve + 1)
		{
			return new DbPoolSplit(connectionString, connectionString);
		}
		string shared = Set(connectionString, "Maximum Pool Size", (max - reserve).ToString(CultureInfo.InvariantCulture));
		string search = Set(connectionString, "Maximum Pool Size", reserve.ToString(CultureInfo.InvariantCulture));
		return new DbPoolSplit(shared, search);
	}

	private static int ReadMaxPool(string connectionString)
	{
		Match match = Regex.Match(connectionString, "(?:^|;)\\s*Maximum Pool Size\\s*=\\s*(\\d+)", RegexOptions.IgnoreCase);
		if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
		{
			return 0;
		}
		return value;
	}

	private static string Set(string connectionString, string name, string raw)
	{
		if (string.IsNullOrWhiteSpace(raw) || !int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value <= 0)
		{
			return connectionString;
		}
		Regex pattern = new Regex("(^|;)\\s*" + Regex.Escape(name) + "\\s*=[^;]*", RegexOptions.IgnoreCase);
		string written = value.ToString(CultureInfo.InvariantCulture);
		if (pattern.IsMatch(connectionString))
		{
			return pattern.Replace(connectionString, "${1}" + name + "=" + written);
		}
		if (!connectionString.EndsWith(";", System.StringComparison.Ordinal))
		{
			connectionString += ";";
		}
		return connectionString + name + "=" + written;
	}
}
