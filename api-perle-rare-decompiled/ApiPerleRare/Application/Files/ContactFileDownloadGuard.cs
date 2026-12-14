using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Contacts;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Application.Files;

public sealed class ContactFileDownloadGuard
{
	private readonly ApplicationDbContext _db;

	public ContactFileDownloadGuard(ApplicationDbContext db)
	{
		_db = db;
	}

	public async Task<bool> AllowsAsync(string fileName, bool applyFilter, string userLogin, int userId, CancellationToken cancellationToken = default)
	{
		string path = ContactFileAccess.Normalize(fileName);
		if (path.Length == 0)
		{
			return false;
		}
		if (!applyFilter)
		{
			return true;
		}
		string leaf = ContactFileAccess.Leaf(path);
		if (leaf.Length < 8)
		{
			return !ContactFileAccess.IsClientDossier(path);
		}
		bool any = false;
		bool allReadable = true;
		List<ContactFileOwner> contacts = await _db.ContactsRecherche.AsNoTracking()
			.Where((ContactsRecherche c) => (c.CMandat != null && c.CMandat.Contains(leaf))
				|| (c.CQrecherche != null && c.CQrecherche.Contains(leaf))
				|| (c.CContratsSignes != null && c.CContratsSignes.Contains(leaf)))
			.Select((ContactsRecherche c) => new ContactFileOwner
			{
				Mandat = c.CMandat,
				Questionnaire = c.CQrecherche,
				Contrats = c.CContratsSignes,
				Apporteur = c.CApporteur,
				SecondApporteur = c.C2emeApporteur,
				Negociateur = c.CNegociateur,
				SecondNegociateur = c.C2emeNegociateur,
				Conseiller = c.CNomFamilleConseiller,
				SecondConseiller = c.C2emeConseiller
			})
			.ToListAsync(cancellationToken);
		foreach (ContactFileOwner contact in contacts)
		{
			if (!ContactFileAccess.FieldStores(contact.Mandat, path)
				&& !ContactFileAccess.FieldStores(contact.Questionnaire, path)
				&& !ContactFileAccess.FieldStores(contact.Contrats, path))
			{
				continue;
			}
			any = true;
			if (!ContactReadAccess.Allows(true, userLogin, contact.Apporteur, contact.SecondApporteur, contact.Negociateur, contact.SecondNegociateur, contact.Conseiller, contact.SecondConseiller))
			{
				allReadable = false;
			}
		}
		List<MailFileOwner> mails = await _db.Mails.AsNoTracking()
			.Where((Mails m) => (m.Pjmanuel1 != null && m.Pjmanuel1.Contains(leaf))
				|| (m.Pjmanuel2 != null && m.Pjmanuel2.Contains(leaf))
				|| (m.Pjmanuel3 != null && m.Pjmanuel3.Contains(leaf)))
			.Select((Mails m) => new MailFileOwner
			{
				Pj1 = m.Pjmanuel1,
				Pj2 = m.Pjmanuel2,
				Pj3 = m.Pjmanuel3,
				RefContact = m.Refcontact,
				CreatedBy = m.Createdby,
				Sender = m.Envoyeur,
				State = m.State
			})
			.ToListAsync(cancellationToken);
		uint[] contactIds = mails
			.Where((MailFileOwner m) => StoresMail(m, path) && m.RefContact.HasValue && m.RefContact.Value != 0)
			.Select((MailFileOwner m) => m.RefContact.Value)
			.Distinct()
			.ToArray();
		Dictionary<uint, ContactsRecherche> byId = contactIds.Length == 0
			? new Dictionary<uint, ContactsRecherche>()
			: await _db.ContactsRecherche.AsNoTracking()
				.Where((ContactsRecherche c) => contactIds.Contains(c.CRefContact))
				.ToDictionaryAsync((ContactsRecherche c) => c.CRefContact, cancellationToken);
		foreach (MailFileOwner mail in mails)
		{
			if (!StoresMail(mail, path))
			{
				continue;
			}
			any = true;
			ContactsRecherche linked = null;
			if (mail.RefContact.HasValue)
			{
				byId.TryGetValue(mail.RefContact.Value, out linked);
			}
			if (!ContactReadAccess.AllowsMail(true, userLogin, userId, mail.RefContact, mail.CreatedBy, mail.Sender, linked, mail.State))
			{
				allReadable = false;
			}
		}
		return ContactFileAccess.Allows(path, true, any, allReadable);
	}

	private static bool StoresMail(MailFileOwner mail, string path)
	{
		return ContactFileAccess.FieldStores(mail.Pj1, path)
			|| ContactFileAccess.FieldStores(mail.Pj2, path)
			|| ContactFileAccess.FieldStores(mail.Pj3, path);
	}

	private sealed class ContactFileOwner
	{
		public string Mandat { get; set; }

		public string Questionnaire { get; set; }

		public string Contrats { get; set; }

		public string Apporteur { get; set; }

		public string SecondApporteur { get; set; }

		public string Negociateur { get; set; }

		public string SecondNegociateur { get; set; }

		public string Conseiller { get; set; }

		public string SecondConseiller { get; set; }
	}

	private sealed class MailFileOwner
	{
		public string Pj1 { get; set; }

		public string Pj2 { get; set; }

		public string Pj3 { get; set; }

		public uint? RefContact { get; set; }

		public uint? CreatedBy { get; set; }

		public uint? Sender { get; set; }

		public uint State { get; set; }
	}
}
