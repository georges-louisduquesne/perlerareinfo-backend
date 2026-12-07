using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace ApiPerleRare.Application.Mail;

public interface IMailOutbox
{
	Task EnqueueEventAsync(Evenements evenement);

	Task EnqueueMandatAsync(ContactsRecherche before, ContactsRecherche after);

	Task EnqueueProspectAsync(ContactsRecherche created);

	int ReleaseStuck();

	long? ClaimNext();

	MailOutboxMessage Read(long id);

	void Finish(long id, bool sent, int attempts, string error);

	IReadOnlyList<MailOutboxRow> Recent(int take);
}

public sealed class MailOutboxMessage
{
	public long Id { get; set; }

	public string Subject { get; set; }

	public string Html { get; set; }

	public string FromEmail { get; set; }

	public string FromName { get; set; }

	public string To { get; set; }

	public bool HighImportance { get; set; }

	public int Attempts { get; set; }
}

public sealed class MailOutboxRow
{
	public long Id { get; set; }

	public string Kind { get; set; }

	public string Subject { get; set; }

	public string To { get; set; }

	public string Status { get; set; }

	public int Attempts { get; set; }

	public string LastError { get; set; }

	public DateTime CreatedAt { get; set; }

	public DateTime? SentAt { get; set; }
}

/// <summary>
/// File d'envoi. La clé unique empêche un second enregistrement du même fait d'envoyer deux fois.
/// </summary>
public sealed class MailOutbox : IMailOutbox
{
	private const string EnsureSql = @"
CREATE TABLE IF NOT EXISTS mail_outbox (
  MO_Id BIGINT NOT NULL AUTO_INCREMENT,
  MO_Key VARCHAR(80) NOT NULL,
  MO_Kind VARCHAR(40) NOT NULL,
  MO_Subject VARCHAR(300) NOT NULL,
  MO_Html MEDIUMTEXT NOT NULL,
  MO_FromEmail VARCHAR(160) NOT NULL,
  MO_FromName VARCHAR(160) NOT NULL,
  MO_To VARCHAR(500) NOT NULL,
  MO_High TINYINT NOT NULL,
  MO_Status VARCHAR(16) NOT NULL,
  MO_Attempts INT NOT NULL DEFAULT 0,
  MO_LastError VARCHAR(1000) NULL,
  MO_CreatedAt DATETIME NOT NULL,
  MO_UpdatedAt DATETIME NOT NULL,
  MO_NextTryAt DATETIME NOT NULL,
  MO_SentAt DATETIME NULL,
  PRIMARY KEY (MO_Id),
  UNIQUE KEY UX_mail_outbox_key (MO_Key),
  KEY IX_mail_outbox_due (MO_Status, MO_NextTryAt)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci";

	private static bool _tableReady;

	private readonly ApplicationDbContext _db;

	public MailOutbox(ApplicationDbContext db)
	{
		_db = db;
	}

	public async Task EnqueueEventAsync(Evenements evenement)
	{
		if (evenement == null || !AutomaticMail.Watches(evenement.ETypeEvenement))
		{
			return;
		}
		ContactsRecherche contact = null;
		if (evenement.ERefContact.HasValue && evenement.ERefContact.Value > 0)
		{
			uint contactId = evenement.ERefContact.Value;
			contact = await _db.ContactsRecherche.AsNoTracking().FirstOrDefaultAsync((ContactsRecherche c) => c.CRefContact == contactId);
		}
		string negociateur = contact == null ? string.Empty : Person(contact.CNegociateur);
		string conseiller = contact == null ? string.Empty : Person(contact.CNomFamilleConseiller);
		AutomaticMailDraft draft = AutomaticMail.ForEvent(
			evenement.ERefEvenement,
			evenement.ETypeEvenement,
			evenement.ENomContact,
			evenement.ETexte,
			contact?.CIdTypeMission ?? 0,
			evenement.EDate,
			negociateur,
			conseiller);
		await InsertAsync(draft);
	}

	public Task EnqueueMandatAsync(ContactsRecherche before, ContactsRecherche after)
	{
		return InsertAsync(AutomaticMail.ForMandat(before, after));
	}

	public async Task EnqueueProspectAsync(ContactsRecherche created)
	{
		if (created == null || created.CRefFormulaire.GetValueOrDefault() <= 0)
		{
			return;
		}
		string email = MailOf(created.CNegociateur);
		await InsertAsync(AutomaticMail.ForProspect(created.CRefContact, created.CNomFamille, created.CPrenom, email));
	}

	public int ReleaseStuck()
	{
		Ensure();
		using MySqlCommand command = Open().CreateCommand();
		command.CommandText = @"UPDATE mail_outbox
SET MO_Status='pending', MO_LastError='reprise après interruption', MO_UpdatedAt=NOW(), MO_NextTryAt=NOW()
WHERE MO_Status='sending' AND MO_UpdatedAt < DATE_SUB(NOW(), INTERVAL 10 MINUTE)";
		return command.ExecuteNonQuery();
	}

	public long? ClaimNext()
	{
		Ensure();
		using MySqlCommand command = Open().CreateCommand();
		command.CommandText = @"UPDATE mail_outbox
SET MO_Status='sending', MO_Attempts=MO_Attempts+1, MO_UpdatedAt=NOW(), MO_Id=LAST_INSERT_ID(MO_Id)
WHERE MO_Status='pending' AND MO_NextTryAt<=NOW()
ORDER BY MO_Id
LIMIT 1";
		if (command.ExecuteNonQuery() != 1)
		{
			return null;
		}
		command.CommandText = "SELECT LAST_INSERT_ID()";
		object raw = command.ExecuteScalar();
		if (raw == null || raw == DBNull.Value)
		{
			return null;
		}
		long id = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
		return id > 0 ? id : null;
	}

	public MailOutboxMessage Read(long id)
	{
		Ensure();
		using MySqlCommand command = Open().CreateCommand();
		command.CommandText = @"SELECT MO_Id, MO_Subject, MO_Html, MO_FromEmail, MO_FromName, MO_To, MO_High, MO_Attempts
FROM mail_outbox WHERE MO_Id=@id";
		command.Parameters.AddWithValue("@id", id);
		using MySqlDataReader reader = command.ExecuteReader();
		if (!reader.Read())
		{
			return null;
		}
		return new MailOutboxMessage
		{
			Id = reader.GetInt64(0),
			Subject = reader.GetString(1),
			Html = reader.GetString(2),
			FromEmail = reader.GetString(3),
			FromName = reader.GetString(4),
			To = reader.GetString(5),
			HighImportance = reader.GetByte(6) == 1,
			Attempts = reader.GetInt32(7)
		};
	}

	public void Finish(long id, bool sent, int attempts, string error)
	{
		Ensure();
		string status = sent ? "sent" : AutomaticMail.StatusAfterFailure(attempts);
		string trimmed = error ?? string.Empty;
		if (trimmed.Length > 1000)
		{
			trimmed = trimmed.Substring(0, 1000);
		}
		using MySqlCommand command = Open().CreateCommand();
		if (sent)
		{
			command.CommandText = @"UPDATE mail_outbox
SET MO_Status='sent', MO_SentAt=NOW(), MO_UpdatedAt=NOW(), MO_LastError=NULL
WHERE MO_Id=@id";
		}
		else if (status == "failed")
		{
			command.CommandText = @"UPDATE mail_outbox
SET MO_Status='failed', MO_UpdatedAt=NOW(), MO_LastError=@error
WHERE MO_Id=@id";
			command.Parameters.AddWithValue("@error", trimmed);
		}
		else
		{
			int minutes = AutomaticMail.RetryDelayMinutes(attempts);
			command.CommandText = @"UPDATE mail_outbox
SET MO_Status='pending', MO_UpdatedAt=NOW(), MO_LastError=@error,
    MO_NextTryAt=DATE_ADD(NOW(), INTERVAL " + minutes.ToString(CultureInfo.InvariantCulture) + @" MINUTE)
WHERE MO_Id=@id";
			command.Parameters.AddWithValue("@error", trimmed);
		}
		command.Parameters.AddWithValue("@id", id);
		command.ExecuteNonQuery();
	}

	public IReadOnlyList<MailOutboxRow> Recent(int take)
	{
		int limit = take < 1 ? 1 : (take > 100 ? 100 : take);
		Ensure();
		List<MailOutboxRow> rows = new List<MailOutboxRow>();
		using MySqlCommand command = Open().CreateCommand();
		command.CommandText = @"SELECT MO_Id, MO_Kind, MO_Subject, MO_To, MO_Status, MO_Attempts, MO_LastError, MO_CreatedAt, MO_SentAt
FROM mail_outbox ORDER BY MO_Id DESC LIMIT " + limit.ToString(CultureInfo.InvariantCulture);
		using MySqlDataReader reader = command.ExecuteReader();
		while (reader.Read())
		{
			rows.Add(new MailOutboxRow
			{
				Id = reader.GetInt64(0),
				Kind = reader.GetString(1),
				Subject = reader.GetString(2),
				To = reader.GetString(3),
				Status = reader.GetString(4),
				Attempts = reader.GetInt32(5),
				LastError = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
				CreatedAt = reader.GetDateTime(7),
				SentAt = reader.IsDBNull(8) ? null : reader.GetDateTime(8)
			});
		}
		return rows;
	}

	private async Task InsertAsync(AutomaticMailDraft draft)
	{
		if (draft == null || string.IsNullOrWhiteSpace(draft.Key))
		{
			return;
		}
		Ensure();
		string status = string.IsNullOrWhiteSpace(draft.InitialStatus) ? "pending" : draft.InitialStatus.Trim();
		string error = draft.LastError ?? string.Empty;
		if (error.Length > 1000)
		{
			error = error.Substring(0, 1000);
		}
		await _db.Database.ExecuteSqlInterpolatedAsync($@"INSERT IGNORE INTO mail_outbox
(MO_Key, MO_Kind, MO_Subject, MO_Html, MO_FromEmail, MO_FromName, MO_To, MO_High, MO_Status, MO_Attempts, MO_LastError, MO_CreatedAt, MO_UpdatedAt, MO_NextTryAt)
VALUES ({draft.Key}, {draft.Kind}, {Trim(draft.Subject, 300)}, {draft.Html ?? string.Empty}, {draft.FromEmail}, {draft.FromName}, {Trim(draft.To, 500)}, {(draft.HighImportance ? 1 : 0)}, {status}, 0, {(error.Length == 0 ? null : error)}, NOW(), NOW(), NOW())");
	}

	private string Person(string login)
	{
		string wanted = (login ?? string.Empty).Trim();
		if (wanted.Length == 0)
		{
			return string.Empty;
		}
		var row = _db.ConseillersPersonnels.AsNoTracking()
			.Where((ConseillersPersonnels p) => p.CpLogin == wanted)
			.Select((ConseillersPersonnels p) => new { p.CpPrenom, p.CpNomFamille })
			.FirstOrDefault();
		if (row == null)
		{
			return string.Empty;
		}
		return AutomaticMail.PersonName(row.CpPrenom, row.CpNomFamille);
	}

	private string MailOf(string login)
	{
		string wanted = (login ?? string.Empty).Trim();
		if (wanted.Length == 0)
		{
			return string.Empty;
		}
		return _db.ConseillersPersonnels.AsNoTracking()
			.Where((ConseillersPersonnels p) => p.CpLogin == wanted)
			.Select((ConseillersPersonnels p) => p.CpMel)
			.FirstOrDefault() ?? string.Empty;
	}

	private void Ensure()
	{
		if (_tableReady)
		{
			return;
		}
		// DDL on the request connection would commit the open save. Use another connection.
		MySqlConnection current = (MySqlConnection)_db.Database.GetDbConnection();
		string connectionString = current.ConnectionString;
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			connectionString = _db.Database.GetConnectionString();
		}
		using MySqlConnection connection = new MySqlConnection(connectionString);
		connection.Open();
		using MySqlCommand command = connection.CreateCommand();
		command.CommandText = EnsureSql;
		command.ExecuteNonQuery();
		_tableReady = true;
	}

	private MySqlConnection Open()
	{
		MySqlConnection connection = (MySqlConnection)_db.Database.GetDbConnection();
		if (connection.State != ConnectionState.Open)
		{
			connection.Open();
		}
		return connection;
	}

	private static string Trim(string value, int max)
	{
		string text = value ?? string.Empty;
		return text.Length <= max ? text : text.Substring(0, max);
	}
}
