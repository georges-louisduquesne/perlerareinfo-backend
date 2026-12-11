using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Abstractions;
using ApiPerleRare.Controllers;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ApiPerleRare.Application.Contacts;

public sealed class ListContactsRechercheAccueilUseCase : IListContactsRechercheAccueilUseCase
{
	private readonly IApplicationDbContext _context;

	private readonly IListContactsRechercheExUseCase _listEx;

	private readonly IMemoryCache _cache;

	private readonly IHttpContextAccessor _http;

	public ListContactsRechercheAccueilUseCase(IApplicationDbContext context, IListContactsRechercheExUseCase listEx, IMemoryCache cache, IHttpContextAccessor http)
	{
		_context = context;
		_listEx = listEx;
		_cache = cache;
		_http = http;
	}

	private CancellationToken Stop => _http.HttpContext?.RequestAborted ?? CancellationToken.None;

	public async Task<List<ContactsRechercheAccueil>> Execute(string where, string orderby, int skip, int take, int withAnnonces, int withTaches, bool applyFilter, string userLogin)
	{
		string cacheKey = AccueilListCache.ListKey(userLogin, applyFilter, where, orderby, skip, take, withAnnonces, withTaches);
		if (_cache.TryGetValue(cacheKey, out List<ContactsRechercheAccueil> cached))
		{
			return cached;
		}
		ContactsRechercheEx[] res = (await _listEx.Execute(null, where, orderby, skip, take, applyFilter, userLogin, leanForAccueil: true)).ToArray();
		List<ContactsRechercheAccueil> resa = new List<ContactsRechercheAccueil>(res.Length);
		Dictionary<uint, ContactsRechercheAccueil> byId = new Dictionary<uint, ContactsRechercheAccueil>(res.Length);
		foreach (ContactsRechercheEx cr in res)
		{
			ContactsRechercheAccueil cra = new ContactsRechercheAccueil();
			EFHelper<ContactsRechercheEx>.Copy(cr, cra);
			resa.Add(cra);
			byId[cra.CRefContact] = cra;
		}
		if (resa.Count == 0)
		{
			_cache.Set(cacheKey, resa, AccueilListCache.Ttl);
			return resa;
		}
		// Do not dispose: connection is owned by the EF context.
		DbConnection c = _context.Database.GetDbConnection();
		if (c.State != System.Data.ConnectionState.Open)
		{
			await c.OpenAsync(Stop);
		}
		await FillDoubleCoche(c, resa, Stop);
		if (withAnnonces <= 0 && withTaches <= 0)
		{
			_cache.Set(cacheKey, resa, AccueilListCache.Ttl);
			return resa;
		}
		if (withAnnonces > 0)
		{
			await FillAnnoncesStats(c, resa, byId, Stop);
		}
		if (withTaches > 0)
		{
			await FillTachesStats(c, resa, byId, applyFilter, userLogin, Stop);
		}
		_cache.Set(cacheKey, resa, AccueilListCache.Ttl);
		return resa;
	}

	public async Task<List<AccueilAnnonceNonLueRow>> ExecuteAnnoncesNonLues(string where, bool applyFilter, string userLogin)
	{
		string cacheKey = AccueilListCache.AnnoncesKey(userLogin, applyFilter, where);
		if (_cache.TryGetValue(cacheKey, out List<AccueilAnnonceNonLueRow> cached))
		{
			return cached;
		}
		// Identifiants seuls : la liste accueil a déjà chargé les fiches. Repartir
		// des contacts (pas d'un scan de property_contact) puis IN sur PC_RefContact.
		IQueryable<ContactsRecherche> query = _context.ContactsRecherche.AsNoTracking();
		query = ListContactsRechercheExUseCase.ApplyDefaultFilter(query, applyFilter, userLogin);
		query = EFHelper<ContactsRecherche>.Apply(query, where, null, 0, 0, null);
		List<uint> ids = await query.Select((ContactsRecherche c) => c.CRefContact).ToListAsync(Stop);
		List<AccueilAnnonceNonLueRow> rows = new List<AccueilAnnonceNonLueRow>();
		if (ids.Count == 0)
		{
			_cache.Set(cacheKey, rows, AccueilListCache.Ttl);
			return rows;
		}
		DbConnection c = _context.Database.GetDbConnection();
		if (c.State != System.Data.ConnectionState.Open)
		{
			await c.OpenAsync(Stop);
		}
		rows = await ReadAnnoncesNonLues(c, ids, Stop);
		_cache.Set(cacheKey, rows, AccueilListCache.Ttl);
		return rows;
	}

	private static async Task FillDoubleCoche(DbConnection c, List<ContactsRechercheAccueil> resa, CancellationToken cancellationToken)
	{
		string ids = string.Join(",", resa.Select((ContactsRechercheAccueil x) => x.CRefContact));
		HashSet<uint> closing = new HashSet<uint>();
		await using DbCommand cmd = c.CreateCommand();
		cmd.CommandText = ClientDoubleCoche.BuildSql(ids);
		RequestAbort.Bind(cancellationToken, cmd.Cancel);
		await using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			if (ClientDoubleCoche.TryReadContactId(reader.GetValue(0), out uint contactId))
			{
				closing.Add(contactId);
			}
		}
		ClientDoubleCoche.Apply(resa, closing);
	}

	/// <summary>
	/// Un IN trop long repasse en scan de property_contact (569k lignes).
	/// 80 identifiants restent un range sur IX_property_contact_non_vus.
	/// </summary>
	internal const int AnnonceContactChunk = 80;

	private static readonly Regex IdListPattern = new Regex("^[0-9]+(,[0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

	internal static IEnumerable<string> ChunkIdLists(IReadOnlyList<uint> ids, int chunkSize)
	{
		if (ids == null || ids.Count == 0 || chunkSize <= 0)
		{
			yield break;
		}
		for (int i = 0; i < ids.Count; i += chunkSize)
		{
			int count = Math.Min(chunkSize, ids.Count - i);
			string[] parts = new string[count];
			for (int j = 0; j < count; j++)
			{
				parts[j] = ids[i + j].ToString(CultureInfo.InvariantCulture);
			}
			yield return string.Join(",", parts);
		}
	}

	/// <summary>
	/// L'accueil n'affiche que le nombre de non lues (et conserve la date).
	/// Les compteurs lus / demi / étoile / total restent à 0 : cinq DISTINCT sur le même regroupement dominaient l'appel.
	/// USE INDEX empêche le scan des 569k liens quand la liste d'identifiants grandit.
	/// </summary>
	internal static string BuildAnnoncesStatsSql(string ids)
	{
		if (string.IsNullOrWhiteSpace(ids) || !IdListPattern.IsMatch(ids))
		{
			throw new ArgumentException("Liste d'identifiants de contacts invalide.", nameof(ids));
		}
		return $@"
SELECT pc.PC_RefContact,
  COUNT(DISTINCT CASE WHEN pc.PC_Vu = 0 THEN COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId) END) AS nonlus,
  MIN(p.P_DateCreation) AS max_aff
FROM property_contact pc USE INDEX (IX_property_contact_non_vus)
INNER JOIN property p ON pc.PC_PropertyId=p.P_PropertyId
WHERE pc.PC_RefContact IN ({ids}) AND p.P_DateFin IS NULL AND pc.PC_Actif=1
GROUP BY pc.PC_RefContact";
	}

	private static async Task<List<AccueilAnnonceNonLueRow>> ReadAnnoncesNonLues(DbConnection c, IReadOnlyList<uint> ids, CancellationToken cancellationToken)
	{
		List<AccueilAnnonceNonLueRow> rows = new List<AccueilAnnonceNonLueRow>();
		foreach (string idList in ChunkIdLists(ids, AnnonceContactChunk))
		{
			await using DbCommand cmd = c.CreateCommand();
			cmd.CommandText = BuildAnnoncesStatsSql(idList);
			RequestAbort.Bind(cancellationToken, cmd.Cancel);
			await using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
			while (await reader.ReadAsync(cancellationToken))
			{
				if (reader.IsDBNull(1))
				{
					continue;
				}
				int nb = reader.GetInt32(1);
				if (nb <= 0)
				{
					continue;
				}
				rows.Add(new AccueilAnnonceNonLueRow
				{
					CRefContact = Convert.ToUInt32(reader.GetValue(0)),
					Nb = nb,
					Date = reader.IsDBNull(2) ? null : reader.GetDateTime(2),
				});
			}
		}
		return rows;
	}

	private static async Task FillAnnoncesStats(DbConnection c, List<ContactsRechercheAccueil> resa, Dictionary<uint, ContactsRechercheAccueil> byId, CancellationToken cancellationToken)
	{
		string ids = string.Join(",", resa.Select((ContactsRechercheAccueil x) => x.CRefContact));
		await using DbCommand cmd = c.CreateCommand();
		cmd.CommandText = BuildAnnoncesStatsSql(ids);
		RequestAbort.Bind(cancellationToken, cmd.Cancel);
		await using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			uint contactId = Convert.ToUInt32(reader.GetValue(0));
			if (!byId.TryGetValue(contactId, out ContactsRechercheAccueil cra))
			{
				continue;
			}
			if (!reader.IsDBNull(1))
			{
				int nbAnnoncesNonLues = (cra._NbBiensNonLues = reader.GetInt32(1));
				cra._NbAnnoncesNonLues = nbAnnoncesNonLues;
			}
			if (!reader.IsDBNull(2))
			{
				DateTime? annoncesNonLuesDate = (cra._BiensNonLuesDate = reader.GetDateTime(2));
				cra._AnnoncesNonLuesDate = annoncesNonLuesDate;
			}
		}
	}

	private static async Task FillTachesStats(DbConnection c, List<ContactsRechercheAccueil> resa, Dictionary<uint, ContactsRechercheAccueil> byId, bool applyFilter, string userLogin, CancellationToken cancellationToken)
	{
		string ids = string.Join(",", resa.Select((ContactsRechercheAccueil x) => x.CRefContact));
		string filter = (applyFilter ? (" AND T_Qui='" + userLogin + "'") : "");
		await using DbCommand cmd2 = c.CreateCommand();
		cmd2.CommandText = $"SELECT T_Ref_Contact, MIN(T_Date_Realisation) AS Date, COUNT(*) AS nbTaches \r\n                        FROM taches  \r\n                        WHERE T_Ref_Contact IN ({ids}) AND (T_Etat <> 'fait') {filter}\r\n                        GROUP BY t_ref_contact";
		RequestAbort.Bind(cancellationToken, cmd2.Cancel);
		await using DbDataReader reader2 = await cmd2.ExecuteReaderAsync(cancellationToken);
		while (await reader2.ReadAsync(cancellationToken))
		{
			object idObj = reader2.GetValue(0);
			uint id;
			if (idObj is int i2)
			{
				id = (uint)i2;
			}
			else if (idObj is uint ui)
			{
				id = ui;
			}
			else if (idObj is long l)
			{
				id = (uint)l;
			}
			else
			{
				continue;
			}
			if (!byId.TryGetValue(id, out ContactsRechercheAccueil r))
			{
				continue;
			}
			int nbTaches = reader2.GetInt32(2);
			r._AvecTaches = nbTaches > 0;
			if (!reader2.IsDBNull(1) && !(reader2.GetDateTime(1) > DateTime.Now))
			{
				r._NbTaches = nbTaches;
			}
		}
	}
}
