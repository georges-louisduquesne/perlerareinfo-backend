using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Controllers;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ApiPerleRare.Application.Abstractions;

namespace ApiPerleRare.Application.Events;

public sealed class ListClientLastEvenementsUseCase : IListClientLastEvenementsUseCase
{
	private readonly IApplicationDbContext _context;

	private readonly IMemoryCache _cache;

	public ListClientLastEvenementsUseCase(IApplicationDbContext context, IMemoryCache memoryCache)
	{
		_context = context;
		_cache = memoryCache;
	}

	public async Task<SelectResult<ClientLastEvenements>> Execute(EntityQuery query, string userLogin, bool applyNegociateurFilter)
	{
		query ??= new EntityQuery();
		IQueryable<Evenements> evenements = Filtered(userLogin, applyNegociateurFilter);
		string[] clientLastTypes = await EventTypeCache.GetClientLastTypes(_cache, _context);
		if (clientLastTypes.Length > 0 && ClientLastVisitQuery.SkipsFullHistoryCount(query))
		{
			return await LoadRecentPage(evenements, clientLastTypes, query.Take);
		}
		if (clientLastTypes.Length != 0)
		{
			evenements = evenements.Where((Evenements e) => clientLastTypes.Contains(e.ETypeEvenement));
		}
		return await EFHelper<ClientLastEvenements>.Select(Project(evenements), query.Where, query.OrderBy, query.Take, query.Skip, query.Select);
	}

	private async Task<SelectResult<ClientLastEvenements>> LoadRecentPage(IQueryable<Evenements> evenements, string[] types, int take)
	{
		var found = new List<(int Id, DateTime Date)>();
		foreach (string typeName in types)
		{
			string type = typeName;
			var page = await ClientLastVisitQuery.TopOfType(evenements, type, take)
				.Select((Evenements e) => new { e.ERefEvenement, e.EDate })
				.ToListAsync();
			foreach (var row in page)
			{
				found.Add((row.ERefEvenement, row.EDate));
			}
		}
		int[] ids = ClientLastVisitQuery.MergeTopIds(found, take);
		ClientLastEvenements[] items;
		if (ids.Length == 0)
		{
			items = Array.Empty<ClientLastEvenements>();
		}
		else
		{
			List<ClientLastEvenements> rows = await Project(
				_context.Evenements.AsNoTracking().Where((Evenements e) => ids.Contains(e.ERefEvenement)))
				.ToListAsync();
			var rank = new Dictionary<int, int>(ids.Length);
			for (int i = 0; i < ids.Length; i++)
			{
				rank[ids[i]] = i;
			}
			rows.Sort((a, b) => rank[a.ERefEvenement].CompareTo(rank[b.ERefEvenement]));
			items = rows.ToArray();
		}
		EncodingHelper.FixEncodingInEnumerable(items);
		EFHelper<ClientLastEvenements>.ConvertPhpSerializedToJson(items);
		return new SelectResult<ClientLastEvenements>
		{
			Items = items,
			Total = items.Length
		};
	}

	private IQueryable<Evenements> Filtered(string userLogin, bool applyNegociateurFilter)
	{
		IQueryable<Evenements> evenements = _context.Evenements.AsNoTracking();
		evenements = evenements.Where((Evenements q) => q.EStatut == 1);
		DateTime today = DateTime.Today;
		evenements = evenements.Where((Evenements e) => e.EDate < today);
		evenements = evenements.Where((Evenements e) => e.ERefContactNavigation.CStatut == "CLIENT ACTIF" || e.ERefContactNavigation.CStatut == "CLIENT MORT");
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
		return evenements;
	}

	private static IQueryable<ClientLastEvenements> Project(IQueryable<Evenements> evenements)
	{
		return evenements.Select((Evenements e) => new ClientLastEvenements
		{
			ERefEvenement = e.ERefEvenement,
			EDate = e.EDate,
			EDateCreation = e.EDateCreation,
			CStatut = e.ERefContactNavigation.CStatut,
			ETypeEvenement = e.ETypeEvenement,
			CNomFamille = e.ERefContactNavigation.CNomFamille,
			CNomFamilleConseiller = e.ERefContactNavigation.CNomFamilleConseiller,
			BCp = e.ERefBienNavigation.BCp,
			BAdresse = e.ERefBienNavigation.BAdresse,
			ETexte = e.ETexte,
			EAppointmentId = e.EAppointmentId,
			ERefContact = e.ERefContact,
			CIRef = e.ERefCtcInter,
			CIPrenom = e.ERefCtcInterNavigation.CPrenom,
			CINom = e.ERefCtcInterNavigation.CNom,
			INomIntermediaire = e.ERefInterDNavigation.INomIntermediaire,
			EConseiller_PS = ((e.ERefConseillerNavigation != null) ? e.ERefConseillerNavigation.CpPhotoSignature : null)
		});
	}
}
