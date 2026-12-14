using System;

namespace ApiPerleRare.Application.Exchange;

/// <summary>
/// Une suppression vise la boîte demandée. L'identifiant Exchange stocké
/// appartient à l'organisateur : nettoyer une autre boîte ne doit pas l'effacer
/// ni supprimer le rendez-vous de l'organisateur.
/// </summary>
public static class AppointmentMailboxDelete
{
	public readonly struct Target
	{
		public int MailboxId { get; init; }

		public string AppointmentId { get; init; }

		public bool ClearStoredAppointmentId { get; init; }
	}

	public static Target ForRequestedMailbox(int requestedMailboxId, int? organizerId, string storedAppointmentId)
	{
		bool organizerKnown = organizerId.HasValue;
		bool ownsStoredId = !organizerKnown || organizerId.Value == requestedMailboxId;
		string appointmentId = ownsStoredId && !string.IsNullOrWhiteSpace(storedAppointmentId)
			? storedAppointmentId
			: null;
		return new Target
		{
			MailboxId = requestedMailboxId,
			AppointmentId = appointmentId,
			ClearStoredAppointmentId = appointmentId != null
		};
	}

	/// <summary>
	/// La copie dans la boîte de celui qui enregistre est un doublon à retirer,
	/// sauf si son adresse est invitée : Exchange vient d'y déposer l'invitation.
	/// </summary>
	public static bool ShouldRemoveCallerCopy(string callerEmail, string[] requiredAttendees, string[] optionalAttendees)
	{
		string smtp = ExchangeOrganizerIdentity.SmtpOrEmpty(callerEmail);
		if (smtp.Length == 0)
		{
			return true;
		}
		return !Listed(requiredAttendees, smtp) && !Listed(optionalAttendees, smtp);
	}

	private static bool Listed(string[] emails, string smtp)
	{
		if (emails == null)
		{
			return false;
		}
		foreach (string raw in emails)
		{
			string invited = ExchangeOrganizerIdentity.SmtpOrEmpty(raw);
			if (invited.Length > 0 && string.Equals(invited, smtp, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}
}
