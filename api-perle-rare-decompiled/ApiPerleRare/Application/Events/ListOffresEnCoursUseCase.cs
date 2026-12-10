using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Controllers;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ApiPerleRare.Application.Abstractions;

namespace ApiPerleRare.Application.Events;

public sealed class ListOffresEnCoursUseCase : IListOffresEnCoursUseCase
{
	private class OffreInfo
	{
		public string ETypeEvenement { get; set; }

		public uint ERefBien { get; set; }

		public uint ERefContact { get; set; }

		public uint ERefConseiller { get; set; }

		public int MaxId { get; set; }

		public DateTime LastDate { get; set; }
	}

	private readonly IApplicationDbContext _context;

	private readonly IMemoryCache _cache;

	private readonly IHttpContextAccessor _http;

	private static readonly SemaphoreSlim ClientIdGate = new SemaphoreSlim(1, 1);

	public ListOffresEnCoursUseCase(IApplicationDbContext context, IMemoryCache memoryCache, IHttpContextAccessor http)
	{
		_context = context;
		_cache = memoryCache;
		_http = http;
	}

	public async Task<SelectResult<ClientEvenements>> Execute(EntityQuery query, uint eRefConseiller, string userLogin, bool applyNegociateurFilter)
	{
		query ??= new EntityQuery();
		List<string> types = (await EventTypeCache.GetTypes(_cache, _context, HomeEventKind.Agence)).ToList();
		types.AddRange(OffresEnCoursSelection.OfferTypes);
		CancellationToken stop = _http.HttpContext?.RequestAborted ?? CancellationToken.None;
		uint[] clientIds = await ActiveClientIds(stop);
		if (clientIds.Length == 0)
		{
			return Empty();
		}
		bool byIds = OffresEnCoursSelection.FilterByContactIds(clientIds.Length);
		string sql = byIds
			? OffresEnCoursSelection.AggregateSql(types, clientIds, eRefConseiller)
			: JoinSql(types, eRefConseiller);
		DbConnection c = _context.Database.GetDbConnection();
		if (c.State != ConnectionState.Open)
		{
			await c.OpenAsync(stop);
		}
		OffreInfo[] infos;
		using (DbCommand cmd = c.CreateCommand())
		{
			cmd.CommandText = sql;
			RequestAbort.Bind(stop, cmd.Cancel);
			await using DbDataReader reader = await cmd.ExecuteReaderAsync(stop);
			infos = reader.ToModels<OffreInfo>();
		}
		OffresEnCoursSelection.Slice[] slices = new OffresEnCoursSelection.Slice[infos.Length];
		for (int i = 0; i < infos.Length; i++)
		{
			OffreInfo info = infos[i];
			slices[i] = new OffresEnCoursSelection.Slice(info.ETypeEvenement, info.ERefBien, info.ERefContact, info.ERefConseiller, info.MaxId, info.LastDate);
		}
		int[] evenementIds = OffresEnCoursSelection.GoodEventIds(slices, DateTime.Today);
		if (evenementIds.Length == 0)
		{
			return Empty();
		}
		IQueryable<Evenements> evenements = _context.Evenements.AsNoTracking();
		evenements = evenements.Where((Evenements e) => evenementIds.Contains(e.ERefEvenement));
		if (applyNegociateurFilter && !string.IsNullOrEmpty(userLogin))
		{
			evenements = evenements.Where((Evenements e) =>
				e.ERefContactNavigation.CNegociateur == userLogin
				|| e.ERefContactNavigation.C2emeNegociateur == userLogin
				|| e.ERefContactNavigation.CNomFamilleConseiller == userLogin
				|| e.ERefContactNavigation.C2emeConseiller == userLogin
				|| e.ERefContactNavigation.CApporteur == userLogin
				|| e.ERefContactNavigation.C2emeApporteur == userLogin);
		}
		IQueryable<ClientEvenements> evQuery = evenements.Select((Evenements e) => new ClientEvenements
		{
			ERefEvenement = e.ERefEvenement,
			EDate = e.EDate,
			EDateCreation = e.EDateCreation,
			CStatut = e.ERefContactNavigation.CStatut,
			ETypeEvenement = e.ETypeEvenement,
			CNomFamille = e.ERefContactNavigation.CNomFamille,
			CNomFamilleConseiller = e.ERefContactNavigation.CNomFamilleConseiller,
			CMttHono = e.ERefContactNavigation.CMttHono,
			BRef = e.ERefBienNavigation.BRef,
			BCp = e.ERefBienNavigation.BCp,
			BAdresse = e.ERefBienNavigation.BAdresse,
			ETexte = e.ETexte,
			ERefContact = e.ERefContact
		});
		return await EFHelper<ClientEvenements>.Select(evQuery, query.Where, query.OrderBy, query.Take, query.Skip, query.Select);
	}

	private async Task<uint[]> ActiveClientIds(CancellationToken stop)
	{
		if (_cache.TryGetValue(OffresEnCoursSelection.ActiveClientCacheKey, out uint[] cached))
		{
			return cached;
		}
		await ClientIdGate.WaitAsync(stop);
		try
		{
			if (_cache.TryGetValue(OffresEnCoursSelection.ActiveClientCacheKey, out cached))
			{
				return cached;
			}
			DbConnection connection = _context.Database.GetDbConnection();
			if (connection.State != ConnectionState.Open)
			{
				await connection.OpenAsync(stop);
			}
			List<uint> ids = new List<uint>();
			using (DbCommand cmd = connection.CreateCommand())
			{
				cmd.CommandText = OffresEnCoursSelection.ActiveClientSql;
				RequestAbort.Bind(stop, cmd.Cancel);
				await using DbDataReader reader = await cmd.ExecuteReaderAsync(stop);
				while (await reader.ReadAsync(stop))
				{
					if (!reader.IsDBNull(0))
					{
						ids.Add(Convert.ToUInt32(reader.GetValue(0)));
					}
				}
			}
			uint[] result = ids.ToArray();
			_cache.Set(OffresEnCoursSelection.ActiveClientCacheKey, result, OffresEnCoursSelection.ActiveClientTtl);
			return result;
		}
		finally
		{
			ClientIdGate.Release();
		}
	}

	private static string JoinSql(IReadOnlyList<string> types, uint eRefConseiller)
	{
		string conseillerWhere = eRefConseiller != 0 ? "AND E_RefConseiller=" + eRefConseiller : "";
		string inTypes = string.Join(", ", types.Select(OffresEnCoursSelection.QuoteType));
		return "\r\nSELECT E_TypeEvenement, E_RefBien, E_RefContact, MAX(E_Date) AS Lastdate, MAX(E_RefEvenement) AS MaxId, E_RefConseiller\r\nFROM evenements e INNER JOIN contacts_recherche c ON e.E_RefContact=c.C_RefContact\r\nWHERE E_TypeEvenement IN (" + inTypes + ") AND E_Statut=1 AND \r\n    E_RefBien IS NOT null AND c.C_Statut='CLIENT ACTIF'  " + conseillerWhere + " \r\nGROUP BY E_TypeEvenement, E_RefBien, E_RefContact, E_RefConseiller";
	}

	private static SelectResult<ClientEvenements> Empty()
	{
		SelectResult<ClientEvenements> selectResult = new SelectResult<ClientEvenements>();
		selectResult.Total = 0;
		selectResult.Items = new ClientEvenements[0];
		return selectResult;
	}
}
