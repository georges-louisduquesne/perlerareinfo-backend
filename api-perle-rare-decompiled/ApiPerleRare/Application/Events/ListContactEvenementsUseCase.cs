using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using ApiPerleRare.Application.Abstractions;

namespace ApiPerleRare.Application.Events;

public sealed class ListContactEvenementsUseCase : IListContactEvenementsUseCase
{
	private readonly IApplicationDbContext _context;

	public ListContactEvenementsUseCase(IApplicationDbContext context)
	{
		_context = context;
	}

	public async Task<List<ContactEvenements>> Execute(EntityQuery query, string userLogin, bool applyFilter)
	{
		query ??= new EntityQuery();
		IQueryable<ContactEvenements> contactEvenements = _context.ContactEvenements.AsNoTracking();
		if (applyFilter)
		{
			if (string.IsNullOrEmpty(userLogin))
			{
				contactEvenements = contactEvenements.Where((ContactEvenements e) => false);
			}
			else
			{
				contactEvenements = contactEvenements.Where((ContactEvenements e) => e.ERefContact == null || e.ERefContact == 0u
					|| _context.ContactsRecherche.Any((ContactsRecherche c) => c.CRefContact == e.ERefContact
						&& (c.CApporteur == userLogin
							|| c.C2emeApporteur == userLogin
							|| c.CNegociateur == userLogin
							|| c.C2emeNegociateur == userLogin
							|| c.CNomFamilleConseiller == userLogin
							|| c.C2emeConseiller == userLogin)));
			}
		}
		contactEvenements = EFHelper<ContactEvenements>.Apply(contactEvenements, query.Where, query.OrderBy, query.Take, query.Skip, query.Select);
		return await contactEvenements.ToListAsync();
	}
}
