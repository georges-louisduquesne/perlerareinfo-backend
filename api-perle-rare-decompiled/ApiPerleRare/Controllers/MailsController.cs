using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ApiPerleRare.Application.Contacts;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using ApiPerleRare.Properties;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ApiPerleRare.Controllers;

[Route("api/[controller]")]
[ApiController]
[EnableCors]
[Authorize]
public class MailsController : ControllerBase
{
	private readonly ApplicationDbContext _context;

	private readonly ILogger<MailsController> _logger;

	private readonly IExchangeService _exchangeService;

	private readonly IUserSessionService _userSessionService;

	private const string _emailRegex = "(?(\")(\".+?(?<!\\\\)\"@)|(([0-9a-z]((\\.(?!\\.))|[-!#\\$%&'\\*\\+/=\\?\\^`\\{\\}\\|~\\w])*)(?<=[0-9a-z])@))(?(\\[)(\\[(\\d{1,3}\\.){3}\\d{1,3}\\])|(([0-9a-z][-0-9a-z]*[0-9a-z]*\\.)+[a-z0-9][\\-a-z0-9]{0,22}[a-z0-9]))";

	public MailsController(ApplicationDbContext context, ILogger<MailsController> logger, IExchangeService exchangeService, IUserSessionService userSessionService)
	{
		_context = context;
		_logger = logger;
		_exchangeService = exchangeService;
		_userSessionService = userSessionService;
	}

	[HttpGet]
	public async Task<ActionResult<SelectResult<Mails>>> GetMails([FromQuery] string select = null, [FromQuery] string where = null, [FromQuery] string orderby = null, [FromQuery] int skip = 0, [FromQuery] int take = 0)
	{
		IQueryable<Mails> query = ApplyMailFilter(_context.Mails);
		return await EFHelper<Mails>.Select(query, where, orderby, take, skip, select);
	}

	[HttpGet("{id}")]
	public async Task<ActionResult<Mails>> GetMail(uint id)
	{
		Mails mail = await _context.Mails.AsNoTracking().FirstOrDefaultAsync((Mails m) => m.Id == id);
		if (!await MayReadMailAsync(mail))
		{
			return NotFound();
		}
		return mail;
	}

	[HttpPost]
	public async Task<ActionResult<Mails>> PostMails(Mails mail)
	{
		try
		{
			if (mail == null)
			{
				return BadRequest();
			}
			if (!await MayReadMailAsync(mail))
			{
				return NotFound();
			}
			mail.Id = 0;
			if (mail.Createdon == default)
			{
				mail.Createdon = DateTime.Now;
			}
			if (mail.Updatedon == default)
			{
				mail.Updatedon = DateTime.Now;
			}
			_context.Mails.Add(mail);
			await _context.SaveChangesAsync();
			return Ok(mail);
		}
		catch (Exception ex)
		{
			return BadRequest(ex.ToString());
		}
	}

	private IQueryable<Mails> ApplyMailFilter(IQueryable<Mails> query)
	{
		if (!_userSessionService.Filter)
		{
			return query;
		}
		string login = this.GetUserLogin();
		if (string.IsNullOrEmpty(login))
		{
			return query.Where((Mails m) => false);
		}
		int userId = this.GetUserId();
		uint me = userId > 0 ? (uint)userId : 0u;
		return query.Where((Mails m) => ((m.Refcontact == null || m.Refcontact == 0) && m.State == 2)
			|| ((m.Refcontact == null || m.Refcontact == 0) && me != 0 && (m.Createdby == me || m.Envoyeur == me))
			|| (m.Refcontact != null && m.Refcontact != 0 && _context.ContactsRecherche.Any((ContactsRecherche c) => c.CRefContact == m.Refcontact
				&& (c.CApporteur == login
					|| c.C2emeApporteur == login
					|| c.CNegociateur == login
					|| c.C2emeNegociateur == login
					|| c.CNomFamilleConseiller == login
					|| c.C2emeConseiller == login))));
	}

	private async Task<bool> MayReadMailAsync(Mails mail)
	{
		if (mail == null)
		{
			return false;
		}
		ContactsRecherche contact = null;
		if (_userSessionService.Filter && mail.Refcontact.HasValue && mail.Refcontact.Value != 0)
		{
			uint contactId = mail.Refcontact.Value;
			contact = await _context.ContactsRecherche.AsNoTracking().FirstOrDefaultAsync((ContactsRecherche c) => c.CRefContact == contactId);
		}
		return ContactReadAccess.AllowsMail(_userSessionService.Filter, this.GetUserLogin(), this.GetUserId(), mail.Refcontact, mail.Createdby, mail.Envoyeur, contact, mail.State);
	}

	private ActionResult<string> SendMail([FromQuery] int mailId, [FromQuery] bool force = false)
	{
		Mails mail = _context.Mails.Single((Mails m) => (long)m.Id == (long)mailId);
		if (mail.State == 6 && !force)
		{
			return "Mail déjà envoyé";
		}
		try
		{
			ConseillersPersonnels sender = _context.ConseillersPersonnels.FirstOrDefault((ConseillersPersonnels cp) => (uint?)cp.CpRefConseiller == mail.Envoyeur);
			if (sender == null)
			{
				throw new Exception("CP " + mail.Refcontact + " introuvable");
			}
			string sujet = EncodingHelper.FixEncoding(mail.Subject);
			string contents = mail.Contents;
			if (!contents.Contains("<html"))
			{
				contents = Resources.MailTemplate.Replace("%CONTENTS%", contents);
			}
			List<MailAttachment> attachments = new List<MailAttachment>();
			throw new Exception("A finir !!!");
		}
		catch (Exception ex)
		{
			mail.State = 7u;
			mail.Error = ex.ToString();
			if (mail.Error.Length > 990)
			{
				mail.Error = mail.Error.Substring(0, 990);
			}
			_logger.LogError("Exception envoi de mail (" + mailId + ")", ex);
			_exchangeService.SendError("Exception envoi de mail (" + mailId + ")", ex.ToString());
		}
		_context.SaveChanges();
		return mail.Error ?? "OK";
	}

	private string GetEmails(string value, out string[] emails)
	{
		List<string> list = new List<string>();
		if (value != null)
		{
			list.AddRange(from Match m in Regex.Matches(value, "(?(\")(\".+?(?<!\\\\)\"@)|(([0-9a-z]((\\.(?!\\.))|[-!#\\$%&'\\*\\+/=\\?\\^`\\{\\}\\|~\\w])*)(?<=[0-9a-z])@))(?(\\[)(\\[(\\d{1,3}\\.){3}\\d{1,3}\\])|(([0-9a-z][-0-9a-z]*[0-9a-z]*\\.)+[a-z0-9][\\-a-z0-9]{0,22}[a-z0-9]))", RegexOptions.IgnoreCase)
				select m.Value);
		}
		emails = list.ToArray();
		return string.Join(", ", emails);
	}
}
