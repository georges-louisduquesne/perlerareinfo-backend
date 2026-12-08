using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Application.Exchange;

public sealed class ConseillerMailboxLookup : IConseillerMailboxLookup
{
	private readonly IApplicationDbContext _db;

	private List<ConseillerMailbox> _all;

	public ConseillerMailboxLookup(IApplicationDbContext db)
	{
		_db = db;
	}

	public ConseillerMailbox GetByConseillerId(int conseillerId)
	{
		var cp = (from c in _db.ConseillersPersonnels
			where (long)c.CpRefConseiller == (long)conseillerId
			select new { c.CpMel, c.CpMelMotDePasse, c.CpPrenom, c.CpNomFamille }).SingleOrDefault();
		if (cp == null)
		{
			throw new Exception($"Aucun conseiller '{conseillerId}'");
		}
		return new ConseillerMailbox
		{
			Email = cp.CpMel,
			Password = cp.CpMelMotDePasse,
			DisplayName = ConseillerDisplayName(cp.CpPrenom, cp.CpNomFamille)
		};
	}

	public ConseillerMailbox GetByEmail(string email)
	{
		string mail = (email ?? string.Empty).Trim();
		var cp = (from c in _db.ConseillersPersonnels
			where c.CpMel == mail
			select new { c.CpMel, c.CpMelMotDePasse, c.CpPrenom, c.CpNomFamille }).FirstOrDefault();
		if (cp == null)
		{
			throw new Exception("Aucun conseiller pour cette adresse");
		}
		return new ConseillerMailbox
		{
			Email = cp.CpMel,
			Password = cp.CpMelMotDePasse,
			DisplayName = ConseillerDisplayName(cp.CpPrenom, cp.CpNomFamille)
		};
	}

	public ConseillerMailbox FindByEmail(string email)
	{
		string mail = (email ?? string.Empty).Trim();
		if (mail.Length == 0)
		{
			return null;
		}
		foreach (ConseillerMailbox box in All())
		{
			if (string.Equals(box.Email, mail, StringComparison.OrdinalIgnoreCase))
			{
				return box;
			}
		}
		return null;
	}

	public ConseillerMailbox FindByDisplayName(string displayName)
	{
		string wanted = SalonCalendarDisplay.FoldName(displayName);
		if (wanted.Length == 0)
		{
			return null;
		}
		foreach (ConseillerMailbox box in All())
		{
			if (SalonCalendarDisplay.FoldName(box.DisplayName) == wanted)
			{
				return box;
			}
		}
		return null;
	}

	public async Task<ConseillerMailbox> GetByConseillerIdAsync(int conseillerId)
	{
		var cp = await (from c in _db.ConseillersPersonnels
			where (long)c.CpRefConseiller == (long)conseillerId
			select new { c.CpMel, c.CpMelMotDePasse, c.CpPrenom, c.CpNomFamille }).SingleOrDefaultAsync();
		if (cp == null)
		{
			throw new Exception($"Aucun conseiller '{conseillerId}'");
		}
		return new ConseillerMailbox
		{
			Email = cp.CpMel,
			Password = cp.CpMelMotDePasse,
			DisplayName = ConseillerDisplayName(cp.CpPrenom, cp.CpNomFamille)
		};
	}

	private List<ConseillerMailbox> All()
	{
		if (_all != null)
		{
			return _all;
		}
		_all = (from c in _db.ConseillersPersonnels
			select new { c.CpMel, c.CpMelMotDePasse, c.CpPrenom, c.CpNomFamille }).ToList()
			.Select((row) => new ConseillerMailbox
			{
				Email = row.CpMel,
				Password = row.CpMelMotDePasse,
				DisplayName = ConseillerDisplayName(row.CpPrenom, row.CpNomFamille)
			})
			.Where((ConseillerMailbox box) => !string.IsNullOrWhiteSpace(box.Email))
			.ToList();
		return _all;
	}

	private static string ConseillerDisplayName(string prenom, string nom)
	{
		return string.Join(" ", new string[] { prenom, nom }.Where((string part) => !string.IsNullOrWhiteSpace(part)).Select((string part) => part.Trim()));
	}
}
