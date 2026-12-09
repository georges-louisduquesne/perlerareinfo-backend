using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ApiPerleRare.Application.Exchange;
using ApiPerleRare.Controllers;
using Microsoft.Exchange.WebServices.Data;
using Xunit;

namespace ApiPerleRare.Tests;

public class UnreadEmailUseCaseTests
{
	[Fact]
	public void List_returns_the_inbox_from_the_conseiller_mailbox()
	{
		UnreadEmailsResponse inbox = new UnreadEmailsResponse
		{
			Items =
			{
				new UnreadEmailItem { Id = "a", Subject = "Visite" }
			}
		};
		RecordingExchange exchange = new RecordingExchange { Inbox = inbox };
		GetUnreadEmailsUseCase useCase = new GetUnreadEmailsUseCase(new FixedMailbox(), exchange);

		UnreadEmailsResponse result = useCase.Execute(7);

		Assert.Equal("ada@perle-rare.com", exchange.LastEmail);
		Assert.Equal("secret", exchange.LastPassword);
		Assert.Same(inbox, result);
	}

	[Fact]
	public void List_returns_the_error_message_when_exchange_fails()
	{
		RecordingExchange exchange = new RecordingExchange { Fail = true };
		GetUnreadEmailsUseCase useCase = new GetUnreadEmailsUseCase(new FixedMailbox(), exchange);

		UnreadEmailsResponse result = useCase.Execute(7);

		Assert.Equal("boite indisponible", result.Error);
		Assert.Empty(result.Items);
	}

	[Fact]
	public void Detail_rejects_a_blank_id_without_calling_exchange()
	{
		RecordingExchange exchange = new RecordingExchange();
		GetUnreadEmailUseCase useCase = new GetUnreadEmailUseCase(new FixedMailbox(), exchange);

		UnreadEmailDetailResponse result = useCase.Execute(7, "  ");

		Assert.Equal("Identifiant manquant.", result.Error);
		Assert.Null(exchange.LastItemId);
	}

	[Fact]
	public void Detail_trims_the_id_and_returns_the_message()
	{
		UnreadEmailDetailResponse message = new UnreadEmailDetailResponse
		{
			Id = "item-1",
			Subject = "Compromis"
		};
		RecordingExchange exchange = new RecordingExchange { Detail = message };
		GetUnreadEmailUseCase useCase = new GetUnreadEmailUseCase(new FixedMailbox(), exchange);

		UnreadEmailDetailResponse result = useCase.Execute(7, "  item-1  ");

		Assert.Equal("item-1", exchange.LastItemId);
		Assert.Same(message, result);
	}

	private sealed class FixedMailbox : IConseillerMailboxLookup
	{
		public ConseillerMailbox GetByConseillerId(int conseillerId)
		{
			return new ConseillerMailbox
			{
				Email = "ada@perle-rare.com",
				Password = "secret",
				DisplayName = "Ada"
			};
		}

		public Task<ConseillerMailbox> GetByConseillerIdAsync(int conseillerId) => throw new NotImplementedException();

		public ConseillerMailbox GetByEmail(string email) => throw new NotImplementedException();

		public ConseillerMailbox FindByEmail(string email) => throw new NotImplementedException();

		public ConseillerMailbox FindByDisplayName(string displayName) => throw new NotImplementedException();
	}

	private sealed class RecordingExchange : IExchangeService
	{
		public UnreadEmailsResponse Inbox { get; set; }

		public UnreadEmailDetailResponse Detail { get; set; }

		public bool Fail { get; set; }

		public string LastEmail { get; private set; }

		public string LastPassword { get; private set; }

		public string LastItemId { get; private set; }

		public TimeZoneInfo CurrentTimeZone => TimeZoneInfo.Utc;

		public UnreadEmailsResponse ListUnreadInbox(string email, string password)
		{
			LastEmail = email;
			LastPassword = password;
			if (Fail)
			{
				throw new InvalidOperationException("boite indisponible");
			}
			return Inbox;
		}

		public UnreadEmailDetailResponse GetUnreadEmail(string email, string password, string itemId)
		{
			LastEmail = email;
			LastPassword = password;
			LastItemId = itemId;
			return Detail;
		}

		public int GetUnreadEmails(string email, string password) => throw new NotImplementedException();

		public bool SendMail(string to, string subject, string contents, Action<EmailMessage> complete = null) => throw new NotImplementedException();

		public bool SendMail(string subject, string contents, string senderName, string senderEmail, string senderPassword, string[] to, string[] cc, string[] cci, MailAttachment[] attachments, bool highImportance, Action<EmailMessage> complete = null, string loginEmail = null) => throw new NotImplementedException();

		public bool IsUserAvailable(string callerEmail, string callerPassword, string targetEmail, DateTime start, DateTime end) => throw new NotImplementedException();

		public List<SalonCalendarEvent> GetSalonCalendar(string callerEmail, string callerPassword, DateTime start, DateTime end) => throw new NotImplementedException();

		public TodayAppointmentsResponse GetTodayAppointments(string email, string password) => throw new NotImplementedException();

		public List<ExchangeAppointmentItem> GetAppointments(string email, string password, DateTime from, DateTime to) => throw new NotImplementedException();

		public Task<AddAppointmentRes> AddAppointment(string email, string password, RendezVous rendezVous) => throw new NotImplementedException();

		public Task<RendezVous> FindAppointmentFromERefEvenement(string cpMel, string cpMelMotDePasse, int eRefEvenement, string appointmentId = null) => throw new NotImplementedException();

		public Task<RendezVous> FindAppointmentFromCpeRefEvenement(string cpMel, string cpMelMotDePasse, int cpeRefEvenement, string appointmentId = null) => throw new NotImplementedException();

		public Task<bool> DeleteAppointmentFromERefEvenement(string cpMel, string cpMelMotDePasse, int eRefEvenement, string appointmentId = null) => throw new NotImplementedException();

		public Task<bool> DeleteAppointmentFromCpeRefEvenement(string cpMel, string cpMelMotDePasse, int cpeRefEvenement, string appointmentId = null) => throw new NotImplementedException();

		public Task<bool> DeleteAppointmentById(string cpMel, string cpMelMotDePasse, string appointmentId) => throw new NotImplementedException();
	}
}
