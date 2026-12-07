using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ApiPerleRare.Models;

namespace ApiPerleRare.Application.Mail;

/// <summary>
/// Texte des mails 1 à 13, identique au site. La file les envoie ; le navigateur ne les poste plus.
/// </summary>
public static class AutomaticMail
{
	public const string SupportFrom = "support@perle-rare.com";

	public const string SupportFromName = "Perle Rare";

	public const string ProspectFromName = "Support opérationnel";

	public const string SupportTo = "ct@perle-rare.com, mn@perle-rare.com, gld@perle-rare.com";

	public const string MandatTo = "conseillers@perle-rare.com";

	public const string MandatSubject = "Nouveau mandat signé !";

	public const string AppOrigin = "https://perle-rare.info/";

	public const int MaxAttempts = 5;

	private static readonly HashSet<string> Watched = new HashSet<string>(StringComparer.Ordinal)
	{
		"OFFRE",
		"OFFRE ACCEPTEE",
		"OFFRE REFUSEE",
		"PROSPECT ACTIF > CLIENT ACTIF",
		"CLIENT ACTIF > CLIENT MORT",
		"RV COMPROMIS",
		"RV ACTE AUTHENT"
	};

	private static readonly HashSet<string> StaffTypes = new HashSet<string>(StringComparer.Ordinal)
	{
		"OFFRE",
		"OFFRE ACCEPTEE",
		"OFFRE REFUSEE",
		"RV COMPROMIS",
		"RV ACTE AUTHENT"
	};

	private static readonly HashSet<string> AppointmentTypes = new HashSet<string>(StringComparer.Ordinal)
	{
		"RV COMPROMIS",
		"RV ACTE AUTHENT"
	};

	public static string TypeKey(string type)
	{
		string raw = (type ?? string.Empty).Trim().ToUpperInvariant();
		if (raw.Length == 0)
		{
			return string.Empty;
		}
		StringBuilder compact = new StringBuilder(raw.Length);
		bool space = false;
		foreach (char ch in raw)
		{
			if (char.IsWhiteSpace(ch))
			{
				space = compact.Length > 0;
				continue;
			}
			if (space)
			{
				compact.Append(' ');
				space = false;
			}
			compact.Append(ch);
		}
		while (compact.Length > 0 && compact[compact.Length - 1] == '.')
		{
			compact.Length--;
		}
		return compact.ToString();
	}

	public static bool Watches(string type)
	{
		return Watched.Contains(TypeKey(type));
	}

	public static string EventKey(int eventId)
	{
		return "evt:" + eventId.ToString(CultureInfo.InvariantCulture);
	}

	public static string MandatKey(uint contactId)
	{
		return "mandat:" + contactId.ToString(CultureInfo.InvariantCulture);
	}

	public static string ProspectKey(uint contactId)
	{
		return "prospect:" + contactId.ToString(CultureInfo.InvariantCulture);
	}

	public static AutomaticMailDraft ForEvent(int eventId, string type, string nomContact, string texte, int missionId, DateTime when, string negociateur, string conseiller)
	{
		string key = TypeKey(type);
		if (eventId <= 0 || !Watched.Contains(key))
		{
			return null;
		}
		bool staff = StaffTypes.Contains(key);
		return new AutomaticMailDraft
		{
			Key = EventKey(eventId),
			Kind = "evenement",
			Subject = EventSubject(key, nomContact, missionId, when),
			Html = EventHtml(texte, staff, negociateur, conseiller),
			FromEmail = SupportFrom,
			FromName = SupportFromName,
			To = SupportTo,
			HighImportance = true
		};
	}

	public static bool IsMandatComplet(ContactsRecherche contact)
	{
		if (contact == null)
		{
			return false;
		}
		if (!string.Equals((contact.CStatut ?? string.Empty).Trim(), "client actif", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (string.IsNullOrWhiteSpace(contact.CNomFamilleConseiller))
		{
			return false;
		}
		if (!contact.CDate.HasValue || contact.CDate.Value.Year < 1900)
		{
			return false;
		}
		return contact.CNumeroMandat.HasValue && contact.CNumeroMandat.Value != 0;
	}

	public static AutomaticMailDraft ForMandat(ContactsRecherche before, ContactsRecherche after)
	{
		if (after == null || after.CRefContact == 0 || IsMandatComplet(before) || !IsMandatComplet(after))
		{
			return null;
		}
		string date = after.CDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
		string mission = MissionLetter(after.CIdTypeMission);
		string html = "<p><pre style=\"font-family: Courier;\">"
			+ "Mandat signé le : " + Esc(date) + " <br />\n"
			+ "Négociateur : " + Esc(after.CNegociateur) + " <br />\n"
			+ "Conseiller personnel : " + Esc(after.CNomFamilleConseiller) + " <br />\n"
			+ "Type de mission : " + Esc(mission) + " <br />\n"
			+ "Descriptif contractuel (recherche) : <br /> " + Esc(after.CRecherche)
			+ "</pre></p>";
		return new AutomaticMailDraft
		{
			Key = MandatKey(after.CRefContact),
			Kind = "mandat",
			Subject = MandatSubject,
			Html = html,
			FromEmail = SupportFrom,
			FromName = SupportFromName,
			To = MandatTo,
			HighImportance = false
		};
	}

	public static AutomaticMailDraft ForProspect(uint contactId, string lastName, string firstName, string negotiatorEmail)
	{
		if (contactId == 0)
		{
			return null;
		}
		string name = (lastName ?? string.Empty) + " " + (firstName ?? string.Empty);
		string email = (negotiatorEmail ?? string.Empty).Trim();
		string url = AppOrigin + "#/contact/" + contactId.ToString(CultureInfo.InvariantCulture);
		string html = "<p style=\"font-family:Lucida Sans Unicode, Lucida Sans, Lucida Grande, sans-serif; font-size: 10pt; color: #403152\">"
			+ "<a style=\"color: #403152\" href=\"" + url + "\">" + Esc(name) + "</a>"
			+ "</p>";
		AutomaticMailDraft draft = new AutomaticMailDraft
		{
			Key = ProspectKey(contactId),
			Kind = "prospect-web",
			Subject = "NOUVEAU PROSPECT : " + name,
			Html = html,
			FromEmail = SupportFrom,
			FromName = ProspectFromName,
			To = email,
			HighImportance = false
		};
		if (email.Length == 0)
		{
			draft.InitialStatus = "failed";
			draft.LastError = "Négociateur sans adresse e-mail.";
		}
		return draft;
	}

	public static string PersonName(string firstName, string lastName)
	{
		string first = (firstName ?? string.Empty).Trim();
		string last = (lastName ?? string.Empty).Trim();
		if (last.Length > 0)
		{
			last = last.ToUpperInvariant();
		}
		if (first.Length == 0)
		{
			return last;
		}
		if (last.Length == 0)
		{
			return first;
		}
		return first + " " + last;
	}

	public static string StatusAfterFailure(int attempts)
	{
		return attempts >= MaxAttempts ? "failed" : "pending";
	}

	public static int RetryDelayMinutes(int attempts)
	{
		if (attempts <= 1)
		{
			return 1;
		}
		if (attempts == 2)
		{
			return 5;
		}
		if (attempts == 3)
		{
			return 15;
		}
		return 60;
	}

	private static string EventSubject(string key, string nomContact, int missionId, DateTime when)
	{
		string label = SubjectLabel(key, missionId);
		string nom = Collapse(nomContact);
		string head = nom.Length == 0 ? label : label + " " + nom;
		if (!AppointmentTypes.Contains(key) || when.Year < 1900)
		{
			return head;
		}
		string suffix = "le " + when.ToString("dd/MM/yy", CultureInfo.InvariantCulture)
			+ " à " + when.ToString("HH:mm", CultureInfo.InvariantCulture);
		return head + " " + suffix;
	}

	private static string SubjectLabel(string key, int missionId)
	{
		if (missionId != 2 && missionId != 4)
		{
			return key == "RV ACTE AUTHENT" ? "RV ACTE AUTHENT." : key;
		}
		switch (key)
		{
		case "OFFRE":
			return "DEPOT DE DOSSIER";
		case "OFFRE ACCEPTEE":
			return "DOSSIER ACCEPTE";
		case "OFFRE REFUSEE":
			return "DOSSIER REFUSE";
		case "RV ACTE AUTHENT":
			return "RV SIGNATURE BAIL";
		default:
			return key;
		}
	}

	private static string EventHtml(string texte, bool staff, string negociateur, string conseiller)
	{
		List<string> lines = new List<string>();
		string raw = texte ?? string.Empty;
		if (raw.Length > 0)
		{
			lines.AddRange(raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
		}
		if (staff)
		{
			lines.Add("Négociateur : " + (negociateur ?? string.Empty).Trim());
			lines.Add("Conseiller : " + (conseiller ?? string.Empty).Trim());
		}
		StringBuilder html = new StringBuilder("<div>");
		for (int i = 0; i < lines.Count; i++)
		{
			if (i > 0)
			{
				html.Append(" <br />\n");
			}
			html.Append(Esc(lines[i]));
		}
		html.Append("</div>");
		return html.ToString();
	}

	private static string MissionLetter(int missionId)
	{
		switch (missionId)
		{
		case 1:
			return "A";
		case 2:
			return "L";
		case 3:
			return "V";
		case 4:
			return "B";
		default:
			return string.Empty;
		}
	}

	private static string Collapse(string value)
	{
		string raw = (value ?? string.Empty).Trim();
		if (raw.Length == 0)
		{
			return string.Empty;
		}
		StringBuilder compact = new StringBuilder(raw.Length);
		bool space = false;
		foreach (char ch in raw)
		{
			if (char.IsWhiteSpace(ch))
			{
				space = compact.Length > 0;
				continue;
			}
			if (space)
			{
				compact.Append(' ');
				space = false;
			}
			compact.Append(ch);
		}
		return compact.ToString();
	}

	private static string Esc(string value)
	{
		return (value ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
	}
}

public sealed class AutomaticMailDraft
{
	public string Key { get; set; }

	public string Kind { get; set; }

	public string Subject { get; set; }

	public string Html { get; set; }

	public string FromEmail { get; set; }

	public string FromName { get; set; }

	public string To { get; set; }

	public bool HighImportance { get; set; }

	public string InitialStatus { get; set; } = "pending";

	public string LastError { get; set; }
}
