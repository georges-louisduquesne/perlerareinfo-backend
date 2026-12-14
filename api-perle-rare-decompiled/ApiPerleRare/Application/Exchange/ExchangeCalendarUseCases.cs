using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Abstractions;
using ApiPerleRare.Controllers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Application.Exchange;

public sealed class GetUnreadEmailCountUseCase : IGetUnreadEmailCountUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public GetUnreadEmailCountUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public UnreadEmailCountResponse Execute(int conseillerId)
	{
		try
		{
			ConseillerMailbox cp = _mailboxes.GetByConseillerId(conseillerId);
			return new UnreadEmailCountResponse
			{
				Unread = _exchange.GetUnreadEmails(cp.Email, cp.Password)
			};
		}
		catch (Exception ex)
		{
			return new UnreadEmailCountResponse
			{
				Unread = null,
				Error = ex.ToString()
			};
		}
	}
}

public sealed class GetUnreadEmailsUseCase : IGetUnreadEmailsUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public GetUnreadEmailsUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public UnreadEmailsResponse Execute(int conseillerId)
	{
		try
		{
			ConseillerMailbox cp = _mailboxes.GetByConseillerId(conseillerId);
			return _exchange.ListUnreadInbox(cp.Email, cp.Password);
		}
		catch (Exception ex)
		{
			return new UnreadEmailsResponse
			{
				Error = ex.Message
			};
		}
	}
}

public sealed class GetUnreadEmailUseCase : IGetUnreadEmailUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public GetUnreadEmailUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public UnreadEmailDetailResponse Execute(int conseillerId, string itemId)
	{
		if (string.IsNullOrWhiteSpace(itemId))
		{
			return new UnreadEmailDetailResponse
			{
				Error = "Identifiant manquant."
			};
		}
		try
		{
			ConseillerMailbox cp = _mailboxes.GetByConseillerId(conseillerId);
			return _exchange.GetUnreadEmail(cp.Email, cp.Password, itemId.Trim());
		}
		catch (Exception ex)
		{
			return new UnreadEmailDetailResponse
			{
				Error = ex.Message
			};
		}
	}
}

public sealed class GetTodayAppointmentsUseCase : IGetTodayAppointmentsUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public GetTodayAppointmentsUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public TodayAppointmentsResponse Execute(int conseillerId)
	{
		try
		{
			ConseillerMailbox cp = _mailboxes.GetByConseillerId(conseillerId);
			return _exchange.GetTodayAppointments(cp.Email, cp.Password);
		}
		catch (Exception ex)
		{
			return new TodayAppointmentsResponse
			{
				Error = ex.ToString()
			};
		}
	}
}

public sealed class GetAppointmentsUseCase : IGetAppointmentsUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public GetAppointmentsUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public AppointmentsResponse Execute(string key, DateTime from, DateTime to, int callerId, bool callerIsAdmin)
	{
		try
		{
			ConseillerMailbox caller = _mailboxes.GetByConseillerId(callerId);
			if (!AgendaReadAccess.Allows(callerId, callerIsAdmin, key, caller.Email))
			{
				return new AppointmentsResponse
				{
					Error = "Agenda non autorisé.",
					Appointments = new System.Collections.Generic.List<ExchangeAppointmentItem>()
				};
			}
			string token = (key ?? string.Empty).Trim();
			ConseillerMailbox target = int.TryParse(token, out int conseillerId)
				? _mailboxes.GetByConseillerId(conseillerId)
				: _mailboxes.GetByEmail(token);
			return new AppointmentsResponse
			{
				Appointments = _exchange.GetAppointments(target.Email, target.Password, from, to)
			};
		}
		catch (Exception ex)
		{
			return new AppointmentsResponse
			{
				Error = ex.Message,
				Appointments = new System.Collections.Generic.List<ExchangeAppointmentItem>()
			};
		}
	}
}

public sealed class IsUserAvailableUseCase : IIsUserAvailableUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public IsUserAvailableUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public bool Execute(int conseillerId, string userEmail, DateTime start, DateTime end)
	{
		ConseillerMailbox cp = _mailboxes.GetByConseillerId(conseillerId);
		return _exchange.IsUserAvailable(cp.Email, cp.Password, userEmail, start, end);
	}
}

public sealed class GetSalonCalendarUseCase : IGetSalonCalendarUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	public GetSalonCalendarUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
	}

	public System.Collections.Generic.List<SalonCalendarEvent> Execute(int conseillerId, DateTime start, DateTime end)
	{
		ConseillerMailbox cp = _mailboxes.GetByConseillerId(conseillerId);
		System.Collections.Generic.List<SalonCalendarEvent> events = _exchange.GetSalonCalendar(cp.Email, cp.Password, start, end);
		try
		{
			SalonCalendarDisplay.ApplyTitles(
				events,
				start,
				end,
				_mailboxes.FindByEmail,
				_mailboxes.FindByDisplayName,
				(box, from, to) => _exchange.GetAppointments(box.Email, box.Password, from, to),
				DateTime.UtcNow.AddSeconds(20));
		}
		catch (Exception)
		{
			// Les créneaux restent affichés même si le titre organisateur est illisible.
		}
		return events;
	}
}

public sealed class AddAppointmentUseCase : IAddAppointmentUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	private readonly IApplicationDbContext _db;

	public AddAppointmentUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange, IApplicationDbContext db)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
		_db = db;
	}

	public async Task<AddAppointmentResponse> ExecuteForOrganizer(int conseillerId, RendezVous rendezVous, int callerId, bool callerIsAdmin)
	{
		int cpeId = rendezVous?.CpeRefEvenement ?? 0;
		if (cpeId > 0)
		{
			if (!callerIsAdmin && conseillerId != callerId)
			{
				return new AddAppointmentResponse
				{
					Error = "Agenda non autorisé pour ce conseiller."
				};
			}
			AddAppointmentResponse cpeResult = await Execute(conseillerId, rendezVous);
			if (!string.IsNullOrEmpty(cpeResult.Error) || callerId == conseillerId)
			{
				return cpeResult;
			}
			try
			{
				ConseillerMailbox callerBox = await _mailboxes.GetByConseillerIdAsync(callerId);
				if (AppointmentMailboxDelete.ShouldRemoveCallerCopy(callerBox.Email, rendezVous?.RequiredAttendees, rendezVous?.OptionalAttendees))
				{
					await _exchange.DeleteAppointmentFromCpeRefEvenement(callerBox.Email, callerBox.Password, cpeId);
				}
			}
			catch
			{
			}
			return cpeResult;
		}
		int eventId = rendezVous?.ERefEvenement ?? 0;
		if (!await AgendaMailboxGuard.CanWrite(_db, _mailboxes, _exchange, conseillerId, eventId, callerId, callerIsAdmin))
		{
			return new AddAppointmentResponse
			{
				Error = "Agenda non autorisé pour ce conseiller."
			};
		}
		AddAppointmentResponse result = await Execute(conseillerId, rendezVous);
		if (!string.IsNullOrEmpty(result.Error) || callerId == conseillerId || eventId <= 0)
		{
			return result;
		}
		try
		{
			ConseillerMailbox caller = await _mailboxes.GetByConseillerIdAsync(callerId);
			if (AppointmentMailboxDelete.ShouldRemoveCallerCopy(caller.Email, rendezVous?.RequiredAttendees, rendezVous?.OptionalAttendees))
			{
				await _exchange.DeleteAppointmentFromERefEvenement(caller.Email, caller.Password, eventId);
			}
		}
		catch
		{
			// Le rendez-vous est déjà dans l'agenda choisi.
		}
		return result;
	}

	public async Task<AddAppointmentResponse> Execute(int conseillerId, RendezVous rendezVous)
	{
		try
		{
			ConseillerMailbox cp = await _mailboxes.GetByConseillerIdAsync(conseillerId);
			AddAppointmentRes res = await _exchange.AddAppointment(cp.Email, cp.Password, rendezVous);
			if ((rendezVous?.CpeRefEvenement ?? 0) > 0)
			{
				await PersistCpeAppointmentId(rendezVous.CpeRefEvenement, res?.Id);
			}
			else
			{
				await PersistAppointmentId(rendezVous?.ERefEvenement ?? 0, res?.Id, conseillerId);
			}
			return new AddAppointmentResponse
			{
				Id = res.Id,
				Updated = res.Updated,
				Error = null
			};
		}
		catch (Exception ex)
		{
			return new AddAppointmentResponse
			{
				Error = ex.ToString()
			};
		}
	}

	private async Task PersistAppointmentId(int eventId, string appointmentId, int conseillerId)
	{
		if (eventId <= 0 || string.IsNullOrWhiteSpace(appointmentId))
		{
			return;
		}
		Evenements row = await _db.Evenements.FirstOrDefaultAsync((e) => e.ERefEvenement == eventId);
		if (row == null)
		{
			return;
		}
		row.EAppointmentId = appointmentId;
		if (conseillerId > 0)
		{
			row.ERefConseiller = (uint)conseillerId;
		}
		await _db.SaveChangesAsync();
	}

	private async Task PersistCpeAppointmentId(int eventId, string appointmentId)
	{
		if (eventId <= 0 || string.IsNullOrWhiteSpace(appointmentId))
		{
			return;
		}
		ConseillersPersonnelsEvenements row = await _db.ConseillersPersonnelsEvenements.FirstOrDefaultAsync((e) => e.CpeRefEvenement == eventId);
		if (row == null)
		{
			return;
		}
		row.CpeAppointmentId = appointmentId;
		await _db.SaveChangesAsync();
	}
}

public sealed class FindAppointmentByEvenementUseCase : IFindAppointmentByEvenementUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	private readonly IApplicationDbContext _db;

	public FindAppointmentByEvenementUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange, IApplicationDbContext db)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
		_db = db;
	}

	public async Task<FindAppointmentFromERefEvenementResponse> Execute(int conseillerId, int eRefEvenement)
	{
		List<int> mailboxIds = new List<int>();
		int? organizerId = await AgendaMailboxGuard.EventOrganizerId(_db, eRefEvenement);
		if (organizerId.HasValue)
		{
			mailboxIds.Add(organizerId.Value);
		}
		if (!mailboxIds.Contains(conseillerId))
		{
			mailboxIds.Add(conseillerId);
		}
		string lastError = null;
		foreach (int mailboxId in mailboxIds)
		{
			try
			{
				ConseillerMailbox cp = await _mailboxes.GetByConseillerIdAsync(mailboxId);
				string appointmentId = null;
				if (organizerId.HasValue && mailboxId == organizerId.Value)
				{
					Evenements row = await _db.Evenements.FirstOrDefaultAsync((e) => e.ERefEvenement == eRefEvenement);
					appointmentId = row?.EAppointmentId;
				}
				RendezVous rdv = await _exchange.FindAppointmentFromERefEvenement(cp.Email, cp.Password, eRefEvenement, appointmentId);
				if (rdv != null)
				{
					return new FindAppointmentFromERefEvenementResponse
					{
						Error = null,
						Appointment = rdv,
						OrganizerEmail = cp.Email
					};
				}
			}
			catch (Exception ex)
			{
				lastError = ex.ToString();
			}
		}
		return new FindAppointmentFromERefEvenementResponse
		{
			Error = lastError,
			Appointment = null
		};
	}

	public async Task<FindAppointmentFromERefEvenementResponse> ExecuteForCandidat(int callerId, int cpeRefEvenement)
	{
		if (cpeRefEvenement <= 0)
		{
			return new FindAppointmentFromERefEvenementResponse
			{
				Error = null,
				Appointment = null
			};
		}
		ConseillersPersonnelsEvenements row = await _db.ConseillersPersonnelsEvenements.AsNoTracking()
			.FirstOrDefaultAsync((e) => e.CpeRefEvenement == cpeRefEvenement);
		string storedId = row?.CpeAppointmentId;
		List<int> mailboxIds = new List<int>();
		if (callerId > 0)
		{
			mailboxIds.Add(callerId);
		}
		List<int> admins = await _db.ConseillersPersonnels.AsNoTracking()
			.Where((c) => c.CpAdmin && c.CpActif == (sbyte)1)
			.Select((c) => (int)c.CpRefConseiller)
			.ToListAsync();
		foreach (int adminId in admins)
		{
			if (!mailboxIds.Contains(adminId))
			{
				mailboxIds.Add(adminId);
			}
		}
		string lastError = null;
		foreach (int mailboxId in mailboxIds)
		{
			try
			{
				ConseillerMailbox cp = await _mailboxes.GetByConseillerIdAsync(mailboxId);
				RendezVous rdv = await _exchange.FindAppointmentFromCpeRefEvenement(cp.Email, cp.Password, cpeRefEvenement, storedId);
				if (rdv != null)
				{
					return new FindAppointmentFromERefEvenementResponse
					{
						Error = null,
						Appointment = rdv,
						OrganizerEmail = CandidatAppointmentMailbox.AgendaMailbox(rdv.AppointmentOrganizer, cp.Email)
					};
				}
			}
			catch (Exception ex)
			{
				lastError = ex.ToString();
			}
		}
		return new FindAppointmentFromERefEvenementResponse
		{
			Error = lastError,
			Appointment = null
		};
	}
}

public sealed class DeleteAppointmentByEvenementUseCase : IDeleteAppointmentByEvenementUseCase
{
	private readonly IConseillerMailboxLookup _mailboxes;

	private readonly IExchangeService _exchange;

	private readonly IApplicationDbContext _db;

	public DeleteAppointmentByEvenementUseCase(IConseillerMailboxLookup mailboxes, IExchangeService exchange, IApplicationDbContext db)
	{
		_mailboxes = mailboxes;
		_exchange = exchange;
		_db = db;
	}

	public async Task<DeleteAppointmentFromERefEvenementResponse> ExecuteIfAllowed(int conseillerId, int eRefEvenement, int callerId, bool callerIsAdmin)
	{
		if (!await AgendaMailboxGuard.CanDelete(_db, _mailboxes, _exchange, conseillerId, eRefEvenement, callerId, callerIsAdmin))
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = "Agenda non autorisé pour ce conseiller.",
				IsDeleted = false
			};
		}
		return await Execute(conseillerId, eRefEvenement);
	}

	public async Task<DeleteAppointmentFromERefEvenementResponse> Execute(int conseillerId, int eRefEvenement)
	{
		try
		{
			Evenements row = await _db.Evenements.FirstOrDefaultAsync((e) => e.ERefEvenement == eRefEvenement);
			int? organizerId = (row != null && row.ERefConseiller.HasValue) ? (int)row.ERefConseiller.Value : null;
			AppointmentMailboxDelete.Target target = AppointmentMailboxDelete.ForRequestedMailbox(conseillerId, organizerId, row?.EAppointmentId);
			bool deleted = false;
			string lastError = null;
			try
			{
				deleted = await DeleteOnMailbox(target.MailboxId, eRefEvenement, target.AppointmentId);
			}
			catch (Exception ex)
			{
				lastError = ex.ToString();
			}
			if (deleted && target.ClearStoredAppointmentId && row != null && !string.IsNullOrEmpty(row.EAppointmentId))
			{
				row.EAppointmentId = null;
				await _db.SaveChangesAsync();
			}
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = deleted ? null : lastError,
				IsDeleted = deleted
			};
		}
		catch (Exception ex)
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = ex.ToString()
			};
		}
	}

	public Task<DeleteAppointmentFromERefEvenementResponse> ExecuteForCandidat(int conseillerId, int cpeRefEvenement)
	{
		return DeleteCandidat(conseillerId, cpeRefEvenement);
	}

	public async Task<DeleteAppointmentFromERefEvenementResponse> ExecuteForCandidatIfAllowed(int conseillerId, int cpeRefEvenement, int callerId, bool callerIsAdmin)
	{
		if (!callerIsAdmin && conseillerId != callerId)
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = "Agenda non autorisé pour ce conseiller.",
				IsDeleted = false
			};
		}
		return await DeleteCandidat(conseillerId, cpeRefEvenement);
	}

	private async Task<DeleteAppointmentFromERefEvenementResponse> DeleteCandidat(int conseillerId, int cpeRefEvenement)
	{
		try
		{
			ConseillersPersonnelsEvenements row = await _db.ConseillersPersonnelsEvenements.FirstOrDefaultAsync((e) => e.CpeRefEvenement == cpeRefEvenement);
			ConseillerMailbox cp = await _mailboxes.GetByConseillerIdAsync(conseillerId);
			bool deleted = await _exchange.DeleteAppointmentFromCpeRefEvenement(cp.Email, cp.Password, cpeRefEvenement, row?.CpeAppointmentId);
			if (deleted && row != null && !string.IsNullOrEmpty(row.CpeAppointmentId))
			{
				row.CpeAppointmentId = null;
				await _db.SaveChangesAsync();
			}
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = null,
				IsDeleted = deleted
			};
		}
		catch (Exception ex)
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = ex.ToString(),
				IsDeleted = false
			};
		}
	}

	public async Task<DeleteAppointmentFromERefEvenementResponse> ExecuteByAppointmentId(int conseillerId, string appointmentId, int callerId, bool callerIsAdmin)
	{
		if (string.IsNullOrWhiteSpace(appointmentId))
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = "Identifiant d'agenda manquant.",
				IsDeleted = false
			};
		}
		if (!callerIsAdmin && conseillerId != callerId)
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = "Agenda non autorisé pour ce conseiller.",
				IsDeleted = false
			};
		}
		try
		{
			ConseillerMailbox cp = await _mailboxes.GetByConseillerIdAsync(conseillerId);
			bool deleted = await _exchange.DeleteAppointmentById(cp.Email, cp.Password, appointmentId.Trim());
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = deleted ? null : "Créneau introuvable.",
				IsDeleted = deleted
			};
		}
		catch (Exception ex)
		{
			return new DeleteAppointmentFromERefEvenementResponse
			{
				Error = ex.ToString(),
				IsDeleted = false
			};
		}
	}

	private async Task<bool> DeleteOnMailbox(int mailboxId, int eRefEvenement, string appointmentId)
	{
		ConseillerMailbox cp = await _mailboxes.GetByConseillerIdAsync(mailboxId);
		return await _exchange.DeleteAppointmentFromERefEvenement(cp.Email, cp.Password, eRefEvenement, appointmentId);
	}
}
