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
			return await LoadRecentPage(clientLastTypes, query.Take, userLogin, applyNegociateurFilter);
		}
		if (clientLastTypes.Length != 0)
		{
			evenements = evenements.Where((Evenements e) => clientLastTypes.Contains(e.ETypeEvenement));
		}
		return await EFHelper<ClientLastEvenements>.Select(Project(evenements), query.Where, query.OrderBy, query.Take, query.Skip, query.Select);
	}

	private async Task<SelectResult<ClientLastEvenements>> LoadRecentPage(string[] types, int take, string userLogin, bool applyNegociateurFilter)
	{
		bool restrictToUser = applyNegociateurFilter && !string.IsNullOrEmpty(userLogin);
		IQueryable<Evenements> source = restrictToUser ? Filtered(userLogin, true) : DatedActive();
		var found = new List<(int Id, DateTime Date)>();
		foreach (string typeName in types)
		{
			string type = typeName;
			if (restrictToUser)
			{
				var own = await ClientLastVisitQuery.TopOfType(source, type, take)
					.Select((Evenements e) => new { e.ERefEvenement, e.EDate })
					.ToListAsync();
				foreach (var row in own)
				{
					found.Add((row.ERefEvenement, row.EDate));
				}
				continue;
			}
			int window = ClientLastVisitQuery.CandidateWindow(take);
			int max = ClientLastVisitQuery.MaxCandidatesPerType(take);
			int skip = 0;
			int kept = 0;
			while (kept < take && skip < max)
			{
				var page = await ClientLastVisitQuery.TopOfType(source, type, window, skip)
					.Select((Evenements e) => new { e.ERefEvenement, e.EDate, e.ERefContact })
					.ToListAsync();
				if (page.Count == 0)
				{
					break;
				}
				skip += page.Count;
				uint[] contactIds = page
					.Where((row) => row.ERefContact.HasValue)
					.Select((row) => row.ERefContact.Value)
					.Distinct()
					.ToArray();
				Dictionary<uint, ClientLastContactRow> gates = await LoadContactGates(contactIds);
				foreach (var row in page)
				{
					if (!row.ERefContact.HasValue || !gates.TryGetValue(row.ERefContact.Value, out ClientLastContactRow gate))
					{
						continue;
					}
					if (!ClientLastVisitQuery.AcceptsHomeContact(
						gate.Statut,
						false,
						null,
						gate.Negociateur,
						gate.Negociateur2,
						gate.Conseiller,
						gate.Conseiller2,
						gate.Apporteur,
						gate.Apporteur2))
					{
						continue;
					}
					found.Add((row.ERefEvenement, row.EDate));
					kept++;
					if (kept >= take)
					{
						break;
					}
				}
				if (page.Count < window)
				{
					break;
				}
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

	private async Task<Dictionary<uint, ClientLastContactRow>> LoadContactGates(uint[] contactIds)
	{
		if (contactIds == null || contactIds.Length == 0)
		{
			return new Dictionary<uint, ClientLastContactRow>();
		}
		List<ClientLastContactRow> rows = await _context.ContactsRecherche.AsNoTracking()
			.Where((ContactsRecherche c) => contactIds.Contains(c.CRefContact))
			.Select((ContactsRecherche c) => new ClientLastContactRow
			{
				Id = c.CRefContact,
				Statut = c.CStatut,
				Negociateur = c.CNegociateur,
				Negociateur2 = c.C2emeNegociateur,
				Conseiller = c.CNomFamilleConseiller,
				Conseiller2 = c.C2emeConseiller,
				Apporteur = c.CApporteur,
				Apporteur2 = c.C2emeApporteur,
			})
			.ToListAsync();
		return rows.ToDictionary((row) => row.Id);
	}

	/// <summary>
	/// Événements passés encore actifs, sans jointure. L'accueil admin s'arrête
	/// sur l'index (type, statut, date) puis vérifie le contact sur cette page.
	/// </summary>
	private IQueryable<Evenements> DatedActive()
	{
		DateTime today = DateTime.Today;
		return _context.Evenements.AsNoTracking()
			.Where((Evenements e) => e.EStatut == 1 && e.EDate < today);
	}

	private IQueryable<Evenements> Filtered(string userLogin, bool applyNegociateurFilter)
	{
		IQueryable<Evenements> evenements = DatedActive();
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

	private sealed class ClientLastContactRow
	{
		public uint Id { get; set; }

		public string Statut { get; set; }

		public string Negociateur { get; set; }

		public string Negociateur2 { get; set; }

		public string Conseiller { get; set; }

		public string Conseiller2 { get; set; }

		public string Apporteur { get; set; }

		public string Apporteur2 { get; set; }
	}
}
