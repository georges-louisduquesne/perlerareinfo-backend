using System;
using System.Collections.Generic;

namespace ApiPerleRare.Application.Events;

/// <summary>
/// TEL / MAIL / WA et CR VISITE se journalisent au jour le jour : pas de date future.
/// L'heure ne compte pas. Une date déjà future, laissée identique, reste enregistrable
/// (mise à jour technique d'un historique).
/// </summary>
public static class PastOnlyEventDates
{
	public const string RejectionMessage =
		"Cet évènement ne peut être daté que dans le passé ou aujourd'hui.";

	static readonly HashSet<string> Types = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"TEL IN",
		"TEL OUT",
		"MAIL IN",
		"MAIL OUT",
		"WA IN",
		"WA OUT",
		"WHATS APP IN",
		"WHATS APP OUT",
		"CR VISITE",
	};

	public static bool ForbidsFuture(string type)
	{
		if (string.IsNullOrWhiteSpace(type))
		{
			return false;
		}
		string normalized = string.Join(" ", type.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
		return Types.Contains(normalized);
	}

	public static bool IsAfterToday(DateTime eventDate, DateTime utcNow)
	{
		return eventDate.Date > ParisToday(utcNow);
	}

	/// <summary>Création : refuse une date strictement après aujourd'hui à Paris.</summary>
	public static bool RejectsNew(string type, DateTime eventDate, DateTime utcNow)
	{
		return ForbidsFuture(type) && IsAfterToday(eventDate, utcNow);
	}

	/// <summary>Modification : refuse de déplacer le jour vers le futur. Le même jour reste accepté.</summary>
	public static bool RejectsChange(string type, DateTime eventDate, DateTime previousDate, DateTime utcNow)
	{
		if (!RejectsNew(type, eventDate, utcNow))
		{
			return false;
		}
		return eventDate.Date != previousDate.Date;
	}

	public static DateTime ParisToday(DateTime now)
	{
		DateTime utc = now.Kind == DateTimeKind.Local
			? now.ToUniversalTime()
			: DateTime.SpecifyKind(now, DateTimeKind.Utc);
		return TimeZoneInfo.ConvertTimeFromUtc(utc, ParisZone()).Date;
	}

	static TimeZoneInfo ParisZone()
	{
		try
		{
			return TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
		}
		catch (TimeZoneNotFoundException)
		{
			return TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
		}
	}
}
