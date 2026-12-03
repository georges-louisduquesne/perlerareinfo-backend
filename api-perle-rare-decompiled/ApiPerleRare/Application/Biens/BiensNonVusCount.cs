using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading;
using ApiPerleRare.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace ApiPerleRare.Application.BiensNonVus;

/// <summary>
/// Somme des biens actifs non lus des clients actifs en recherche active
/// (C_TypeRecherche = 0 : ni en pause, ni recherche terminée) pour lesquels
/// le login est apporteur, négociateur ou conseiller (titulaire ou second).
/// Un RV COMPROMIS ou RV ACTE AUTHENT. actif sort le client de la recherche active.
/// Le décompte d'un client est celui de la 7e colonne de l'accueil
/// (PC_Actif, PC_Vu = 0, bien sans date de fin, doublons d'agences fusionnés).
/// La pastille est la somme de ces volumes. Une branche par colonne de rôle :
/// un OR empêchait l'index.
/// </summary>
internal static class BiensNonVusCount
{
	/// <summary>
	/// La barre du haut interroge toutes les 30 s, souvent depuis plusieurs onglets.
	/// Trois minutes évitent de relancer le SQL à chaque poll ; un seul vol par login
	/// empêche ces onglets de lancer la requête en parallèle.
	/// </summary>
	internal static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(3);

	private static readonly ConcurrentDictionary<string, Lazy<NonVusSnapshot>> InFlight = new();

	private static readonly string[] RoleColumns =
	{
		"C_Apporteur",
		"C_2emeApporteur",
		"C_Negociateur",
		"C_2emeNegociateur",
		"C_NomFamilleConseiller",
		"C_2emeConseiller",
	};

	internal static int RoleCount => RoleColumns.Length;

	internal static string RoleParameter(int index)
	{
		return "@login" + index;
	}

	internal static readonly string Sql = BuildSql();

	internal static string CacheKey(string login)
	{
		return "biens-non-vus:" + (login ?? "");
	}

	internal static NonVusSnapshot GetOrCompute(IMemoryCache cache, string login, Func<NonVusSnapshot> compute)
	{
		return GetOrCompute(cache, login, compute, CacheTtl);
	}

	internal static NonVusSnapshot GetOrCompute(IMemoryCache cache, string login, Func<NonVusSnapshot> compute, TimeSpan ttl)
	{
		string key = CacheKey(login);
		if (cache.TryGetValue(key, out NonVusSnapshot cached))
		{
			return cached;
		}
		Lazy<NonVusSnapshot> created = new Lazy<NonVusSnapshot>(() =>
		{
			if (cache.TryGetValue(key, out NonVusSnapshot ready))
			{
				return ready;
			}
			NonVusSnapshot value = compute();
			cache.Set(key, value, ttl);
			return value;
		}, LazyThreadSafetyMode.ExecutionAndPublication);
		Lazy<NonVusSnapshot> flight = InFlight.GetOrAdd(key, created);
		try
		{
			return flight.Value;
		}
		finally
		{
			InFlight.TryRemove(new KeyValuePair<string, Lazy<NonVusSnapshot>>(key, flight));
		}
	}

	internal static long Sum(IEnumerable<BienNonVuClient> clients)
	{
		long total = 0;
		if (clients == null)
		{
			return 0;
		}
		foreach (BienNonVuClient client in clients)
		{
			if (client != null && client.Nonlus > 0)
			{
				total += client.Nonlus;
			}
		}
		return total;
	}

	internal static BienNonVuClient ReadClient(IDataRecord record)
	{
		long nonlus = ReadCount(record.GetValue(3));
		return new BienNonVuClient
		{
			CRefContact = Convert.ToUInt32(record.GetValue(0)),
			CPrenom = record.IsDBNull(1) ? "" : Convert.ToString(record.GetValue(1)) ?? "",
			CNomFamille = record.IsDBNull(2) ? "" : Convert.ToString(record.GetValue(2)) ?? "",
			Nonlus = nonlus > int.MaxValue ? int.MaxValue : (int)Math.Max(nonlus, 0),
		};
	}

	internal static long ReadCount(object res)
	{
		if (res is long v)
		{
			return v;
		}
		if (res is int i)
		{
			return i;
		}
		if (res == null || res is DBNull)
		{
			Trace.WriteLine("Null récupéré pour Non vu");
			return -1L;
		}
		throw new Exception("Type '" + res.GetType().FullName + "' non géré");
	}

	private static string BuildSql()
	{
		string[] branches = new string[RoleColumns.Length];
		for (int i = 0; i < RoleColumns.Length; i++)
		{
			branches[i] = Branch(RoleColumns[i], RoleParameter(i));
		}
		return "SELECT C_RefContact, C_Prenom, C_NomFamille, COUNT(DISTINCT grp) AS nonlus\nFROM (\n"
			+ string.Join("\nUNION\n", branches)
			+ "\n) non_vus\nGROUP BY C_RefContact, C_Prenom, C_NomFamille\nORDER BY C_NomFamille, C_Prenom";
	}

	private static string Branch(string column, string parameter)
	{
		return $@"SELECT cr.C_RefContact, cr.C_Prenom, cr.C_NomFamille, COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId) AS grp
FROM contacts_recherche cr
INNER JOIN property_contact pc
  ON pc.PC_RefContact = cr.C_RefContact AND pc.PC_Actif = 1 AND pc.PC_Vu = 0
INNER JOIN property p ON p.P_PropertyId = pc.PC_PropertyId AND p.P_DateFin IS NULL
WHERE cr.C_Statut = 'CLIENT ACTIF'
  AND cr.C_TypeRecherche = '0'
  AND cr.{column} = {parameter}
  AND NOT EXISTS (
    SELECT 1 FROM evenements e
    WHERE e.E_RefContact = cr.C_RefContact
      AND e.E_Statut = 1
      AND e.E_TypeEvenement IN ('{BienNotificationGate.TypeCompromis}', '{BienNotificationGate.TypeActe}', '{BienNotificationGate.TypeActeBare}')
  )";
	}
}

internal sealed class NonVusSnapshot
{
	public long Total { get; init; }

	public IReadOnlyList<BienNonVuClient> Clients { get; init; } = Array.Empty<BienNonVuClient>();
}

public sealed class BienNonVuClient
{
	public uint CRefContact { get; set; }

	public string CPrenom { get; set; }

	public string CNomFamille { get; set; }

	public int Nonlus { get; set; }
}
