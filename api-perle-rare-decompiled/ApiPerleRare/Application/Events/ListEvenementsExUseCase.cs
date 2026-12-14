using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Controllers;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ApiPerleRare.Application.Abstractions;

namespace ApiPerleRare.Application.Events;

/// <summary>
/// Colonnes lues par GET Evenements. E_PC_Id et E_PropertyId servent à l’indicateur « bien lié ».
/// BCp et BAdresse viennent du bien lié (RV COMPROMIS, RV ACTE AUTHENT., visites hors accueil).
/// </summary>
public static class EvenementsListShape
{
	public static readonly Expression<Func<Evenements, EvenementsEx>> Project = (Evenements e) => new EvenementsEx
	{
		ERefAnnAgc = e.ERefAnnAgc,
		ECr = e.ECr,
		EDate = e.EDate,
		EDateCreation = e.EDateCreation,
		EMail = e.EMail,
		ENomContact = e.ENomContact,
		EPropertyId = e.EPropertyId,
		EPcId = e.EPcId,
		EAppointmentId = e.EAppointmentId,
		ERefBien = e.ERefBien,
		ERefConseiller = e.ERefConseiller,
		ERefContact = e.ERefContact,
		ERefCtcInter = e.ERefCtcInter,
		ERefEvenement = e.ERefEvenement,
		ERefInterD = e.ERefInterD,
		ERefInterI = e.ERefInterI,
		EStatut = e.EStatut,
		ETexte = e.ETexte,
		ETypeEvenement = e.ETypeEvenement,
		BCp = ((e.ERefBienNavigation != null) ? e.ERefBienNavigation.BCp : null),
		BAdresse = ((e.ERefBienNavigation != null) ? e.ERefBienNavigation.BAdresse : null),
		EConseiller_Nom = ((e.ERefConseillerNavigation != null) ? e.ERefConseillerNavigation.CpNomFamille : null),
		EConseiller_PS = ((e.ERefConseillerNavigation != null) ? e.ERefConseillerNavigation.CpPhotoSignature : null)
	};
}

public sealed class ListEvenementsExUseCase : IListEvenementsExUseCase
{
	private readonly IApplicationDbContext _context;

	private readonly IMemoryCache _cache;

	public ListEvenementsExUseCase(IApplicationDbContext context, IMemoryCache memoryCache)
	{
		_context = context;
		_cache = memoryCache;
	}

	public async Task<List<EvenementsEx>> Execute(EntityQuery query, string option, string userLogin, bool applyNegociateurFilter, CancellationToken cancellationToken = default)
	{
		query ??= new EntityQuery();
		IQueryable<EvenementsEx> evenements = _context.Evenements.AsNoTracking().Select(EvenementsListShape.Project).AsNoTracking();
		evenements = await ApplyDefaultFilter(evenements, option, userLogin, applyNegociateurFilter);
		evenements = EFHelper<EvenementsEx>.Apply(evenements, query.Where, query.OrderBy, query.Take, query.Skip, query.Select);
		return await evenements.ToListAsync(cancellationToken);
	}

	private async Task<IQueryable<T>> ApplyDefaultFilter<T>(IQueryable<T> query, string option, string userLogin, bool applyNegociateurFilter) where T : Evenements
	{
		if (applyNegociateurFilter)
		{
			if (string.IsNullOrEmpty(userLogin))
			{
				query = query.Where((T e) => false);
			}
			else
			{
				query = query.Where((T e) => e.ERefContact == null || e.ERefContact == 0u
					|| e.ERefContactNavigation.CApporteur == userLogin
					|| e.ERefContactNavigation.C2emeApporteur == userLogin
					|| e.ERefContactNavigation.CNegociateur == userLogin
					|| e.ERefContactNavigation.C2emeNegociateur == userLogin
					|| e.ERefContactNavigation.CNomFamilleConseiller == userLogin
					|| e.ERefContactNavigation.C2emeConseiller == userLogin);
			}
		}
		if (option == "prospects")
		{
			query = query.Where((T e) => e.ERefContactNavigation.CStatut == "PROSPECT ACTIF" || e.ERefContactNavigation.CStatut == "PROSPECT MORT");
			string[] prospectionTypes = await EventTypeCache.GetProspectionTypes(_cache, _context);
			if (prospectionTypes.Length != 0)
			{
				query = query.Where((T e) => prospectionTypes.Contains(e.ETypeEvenement));
			}
		}
		return query;
	}
}
