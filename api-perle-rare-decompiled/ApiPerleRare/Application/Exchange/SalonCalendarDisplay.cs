using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ApiPerleRare.Controllers;

namespace ApiPerleRare.Application.Exchange;

/// <summary>
/// Le calendrier d’un salon Exchange remplace le sujet par « Prénom Nom (Perle Rare) ».
/// Le titre réel est celui du rendez-vous dans l’agenda de l’organisateur.
/// </summary>
public static class SalonCalendarDisplay
{
	public const string SupportOperationnel = "Support opérationnel";

	public static bool IsPersonLabel(string subject)
	{
		string name;
		string embedded;
		return TryParsePersonLabel(subject, out name, out embedded);
	}

	public static bool TryParsePersonLabel(string subject, out string name, out string embeddedTitle)
	{
		name = string.Empty;
		embeddedTitle = string.Empty;
		string text = (subject ?? string.Empty).Trim();
		const string tag = "(perle rare)";
		int at = text.ToLowerInvariant().LastIndexOf(tag, StringComparison.Ordinal);
		if (at < 0)
		{
			return false;
		}
		string before = text.Substring(0, at).Trim();
		if (before.Length == 0)
		{
			return false;
		}
		string after = text.Substring(at + tag.Length).Trim();
		after = after.TrimStart('-', '–', '—', ':', ' ').Trim();
		name = before;
		embeddedTitle = after;
		return true;
	}

	public static bool IsSupportOperationnel(string name)
	{
		return FoldName(name) == FoldName(SupportOperationnel);
	}

	/// <summary>Titre affiché : jamais le libellé « Prénom Nom (Perle Rare) », ni « Support opérationnel ».</summary>
	public static string CleanMeetingTitle(string roomSubject, string candidate)
	{
		string title = (candidate ?? string.Empty).Trim();
		if (title.Length == 0)
		{
			return string.Empty;
		}
		string name;
		string embedded;
		if (TryParsePersonLabel(title, out name, out embedded))
		{
			title = embedded.Trim();
		}
		if (title.Length == 0 || IsSupportOperationnel(title))
		{
			return string.Empty;
		}
		string room = (roomSubject ?? string.Empty).Trim();
		if (string.Equals(title, room, StringComparison.OrdinalIgnoreCase)
			&& (IsPersonLabel(room) || IsSupportOperationnel(room)))
		{
			return string.Empty;
		}
		return title;
	}

	public static string PickMeetingTitle(DateTime start, DateTime end, string room, string roomSubject, IEnumerable<ExchangeAppointmentItem> items)
	{
		if (items == null)
		{
			return string.Empty;
		}
		string bestTitle = string.Empty;
		int bestScore = 0;
		foreach (ExchangeAppointmentItem item in items)
		{
			int score = OverlapScore(start, end, room, item);
			if (score <= bestScore)
			{
				continue;
			}
			string title = CleanMeetingTitle(roomSubject, item == null ? null : item.Subject);
			if (title.Length == 0)
			{
				continue;
			}
			bestTitle = title;
			bestScore = score;
		}
		return bestTitle;
	}

	public static void ApplyTitles(
		IList<SalonCalendarEvent> events,
		DateTime windowStart,
		DateTime windowEnd,
		Func<string, ConseillerMailbox> byEmail,
		Func<string, ConseillerMailbox> byName,
		Func<ConseillerMailbox, DateTime, DateTime, IReadOnlyList<ExchangeAppointmentItem>> load,
		DateTime? deadlineUtc = null)
	{
		if (events == null || events.Count == 0)
		{
			return;
		}
		DateTime deadline = deadlineUtc ?? DateTime.MaxValue;
		Dictionary<string, IReadOnlyList<ExchangeAppointmentItem>> cache = new Dictionary<string, IReadOnlyList<ExchangeAppointmentItem>>(StringComparer.OrdinalIgnoreCase);
		foreach (SalonCalendarEvent ev in events)
		{
			if (ev == null)
			{
				continue;
			}
			if (!string.IsNullOrWhiteSpace(ev.Title))
			{
				ev.Title = CleanMeetingTitle(ev.Subject, ev.Title);
				continue;
			}
			string name;
			string embedded;
			if (!TryParsePersonLabel(ev.Subject, out name, out embedded))
			{
				continue;
			}
			if (embedded.Length > 0)
			{
				ev.Title = CleanMeetingTitle(ev.Subject, embedded);
			}
			ConseillerMailbox box = ResolveMailbox(ev, name, byEmail, byName);
			if (box == null || string.IsNullOrWhiteSpace(box.Email) || string.IsNullOrWhiteSpace(box.Password))
			{
				continue;
			}
			IReadOnlyList<ExchangeAppointmentItem> appts;
			if (!cache.TryGetValue(box.Email, out appts))
			{
				if (DateTime.UtcNow >= deadline)
				{
					continue;
				}
				try
				{
					appts = load == null ? null : load(box, windowStart, windowEnd);
				}
				catch (Exception)
				{
					appts = null;
				}
				if (appts == null)
				{
					appts = Array.Empty<ExchangeAppointmentItem>();
				}
				cache[box.Email] = appts;
			}
			string picked = PickMeetingTitle(ev.Start, ev.End, ev.Room, ev.Subject, appts);
			if (picked.Length > 0)
			{
				ev.Title = picked;
			}
		}
	}

	public static string FoldName(string value)
	{
		string text = (value ?? string.Empty).Trim().ToLowerInvariant();
		text = text.Replace('’', '\'').Replace('‘', '\'');
		text = text.Replace("-", " ").Replace("'", " ");
		string decomposed = text.Normalize(NormalizationForm.FormD);
		StringBuilder sb = new StringBuilder(decomposed.Length);
		foreach (char c in decomposed)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				sb.Append(c);
			}
		}
		return string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
	}

	private static ConseillerMailbox ResolveMailbox(
		SalonCalendarEvent ev,
		string name,
		Func<string, ConseillerMailbox> byEmail,
		Func<string, ConseillerMailbox> byName)
	{
		string email = ExchangeOrganizerIdentity.SmtpOrEmpty(ev.OrganizerEmail);
		if (email.Length > 0 && byEmail != null)
		{
			try
			{
				ConseillerMailbox byMail = byEmail(email);
				if (byMail != null && !string.IsNullOrWhiteSpace(byMail.Password))
				{
					return byMail;
				}
			}
			catch (Exception)
			{
			}
		}
		if (byName == null)
		{
			return null;
		}
		try
		{
			return byName(name);
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static int OverlapScore(DateTime start, DateTime end, string room, ExchangeAppointmentItem item)
	{
		if (item == null || item.End <= start || item.Start >= end)
		{
			return 0;
		}
		int score = 10;
		if (Math.Abs((item.Start - start).TotalMinutes) <= 2)
		{
			score += 50;
		}
		if (Math.Abs((item.End - end).TotalMinutes) <= 5)
		{
			score += 15;
		}
		if ((item.End - item.Start).TotalHours >= 12)
		{
			score -= 40;
		}
		if (LocationHintsRoom(item.Location, room))
		{
			score += 25;
		}
		return score;
	}

	private static bool LocationHintsRoom(string location, string room)
	{
		string folded = FoldName(location);
		if (folded.Length == 0)
		{
			return false;
		}
		if (room == "panoramique")
		{
			return folded.Contains("vendome") || folded.Contains("panoramique") || folded.Contains("grande salle");
		}
		if (room == "bis")
		{
			return folded.Contains("saint honore");
		}
		if (room == "opera")
		{
			return folded.Contains("opera");
		}
		return false;
	}
}
