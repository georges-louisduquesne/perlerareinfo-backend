using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Conseillers;
using ApiPerleRare.Application.Files;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using ApiPerleRare.ScheduledTasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Controllers;

[Route("api/[controller]")]
[EnableCors]
[ApiController]
[Authorize]
public class ConseillersPersonnelsController : ControllerBase
{
	private readonly ApplicationDbContext _context;

	private readonly ImportConseillerPhotoUseCase _photo;

	private readonly PublicParcoursPublisher _publicPages;

	private readonly IFirebaseMobileAccessLookup _firebaseMobileAccess;

	public ConseillersPersonnelsController(
		ApplicationDbContext context,
		ImportConseillerPhotoUseCase photo,
		PublicParcoursPublisher publicPages,
		IFirebaseMobileAccessLookup firebaseMobileAccess = null)
	{
		_context = context;
		_photo = photo;
		_publicPages = publicPages;
		_firebaseMobileAccess = firebaseMobileAccess;
	}

	private static readonly string[] RestrictedFilterTokens = new string[13] { "motdepasse", "autologin", "pieceidentite", "datenaissance", "melperso", "adresse", "commentaire", "linkedin", "instagram", "googlebusinessprofile", "cpgoogle", "calendriercal", "origine" };

	private bool IsAdmin => User.IsInRole("Admin");

	internal static bool UsesRestrictedField(string expression)
	{
		if (string.IsNullOrEmpty(expression))
		{
			return false;
		}
		string folded = expression.ToLowerInvariant().Replace("_", "");
		return RestrictedFilterTokens.Any((string t) => folded.Contains(t));
	}

	// Non-admins (agents, associés) need the team directory for Contact, agenda, tâches and mails,
	// but never credentials nor other people's personal data.
	// Mail send does not need CP_MelMotDePasse in this payload: Exchange/SendEmail reads it for the signed-in conseiller.
	/// <summary>
	/// Un PUT de fiche omet les propriétés null (WhenWritingNull). Sans ça, enregistrer
	/// un autre champ effacerait la page web, le portrait du site, le parcours, le titre anglais, le LinkedIn, l’Instagram, la fiche Google ou la carte virtuelle déjà saisis.
	/// Une chaîne vide est un effacement volontaire.
	/// </summary>
	internal static void KeepOmittedWebCopy(ConseillersPersonnels incoming, ConseillersPersonnels stored)
	{
		if (incoming == null || stored == null)
		{
			return;
		}
		if (incoming.CpPageWebFr == null)
		{
			incoming.CpPageWebFr = stored.CpPageWebFr;
		}
		if (incoming.CpPageWebEn == null)
		{
			incoming.CpPageWebEn = stored.CpPageWebEn;
		}
		if (incoming.CpPhotoWeb == null)
		{
			incoming.CpPhotoWeb = stored.CpPhotoWeb;
		}
		if (incoming.CpFonctionEn == null)
		{
			incoming.CpFonctionEn = stored.CpFonctionEn;
		}
		if (incoming.CpParcoursFr == null)
		{
			incoming.CpParcoursFr = stored.CpParcoursFr;
		}
		if (incoming.CpParcoursEn == null)
		{
			incoming.CpParcoursEn = stored.CpParcoursEn;
		}
		if (incoming.CpLinkedIn == null)
		{
			incoming.CpLinkedIn = stored.CpLinkedIn;
		}
		if (incoming.CpInstagram == null)
		{
			incoming.CpInstagram = stored.CpInstagram;
		}
		if (incoming.CpGoogle == null)
		{
			incoming.CpGoogle = stored.CpGoogle;
		}
		if (incoming.CpCarteVirtuelle == null)
		{
			incoming.CpCarteVirtuelle = stored.CpCarteVirtuelle;
		}
	}

	internal static void StripForNonAdmin(ConseillersPersonnels cp, bool isSelf)
	{
		cp.CpMotDePasse = null;
		cp.CpMelMotDePasse = null;
		cp.CpAutoLogin = null;
		cp.CpCalendrierCal = null;
		if (!isSelf)
		{
			cp.CpPieceIdentite = null;
			cp.CpDateNaissance = null;
			cp.CpMelPerso = null;
			cp.CpLinkedIn = null;
			cp.CpInstagram = null;
			cp.CpAdresse = null;
			cp.CpCp = 0;
			cp.CpVille = null;
			cp.CpCommentaire = null;
			cp.CpOrigine = null;
			cp.CpCv = null;
		}
	}

	[HttpGet]
	public async Task<ActionResult<IEnumerable<ConseillersPersonnels>>> GetConseillersPersonnels([FromQuery] string select = null, [FromQuery] string where = null, [FromQuery] string orderby = null, [FromQuery] int skip = 0, [FromQuery] int take = 0)
	{
		bool isAdmin = IsAdmin;
		if (!isAdmin && (UsesRestrictedField(where) || UsesRestrictedField(orderby)))
		{
			return Forbid();
		}
		try
		{
			IQueryable<ConseillersPersonnels> query = _context.ConseillersPersonnels.AsNoTracking();
			query = EFHelper<ConseillersPersonnels>.Apply(query, where, orderby, take, skip, select);
			List<ConseillersPersonnels> res = await query.AsNoTracking().ToListAsync();
			int userId = isAdmin ? 0 : this.GetUserId();
			foreach (ConseillersPersonnels cr in res)
			{
				EncodingHelper.FixEncodingInStringProperties(cr);
				if (!isAdmin)
				{
					StripForNonAdmin(cr, cr.CpRefConseiller == userId);
				}
			}
			return res;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			return BadRequest(ex2.ToString());
		}
	}

	[Authorize(Roles = "Admin")]
	[HttpGet]
	[Route("/api/Negociateurs")]
	public async Task<ActionResult<SelectResult<Negociateur>>> GetNegociateurs([FromQuery] string select = null, [FromQuery] string where = null, [FromQuery] string orderby = null, [FromQuery] int skip = 0, [FromQuery] int take = 0)
	{
		try
		{
			IQueryable<ConseillersPersonnels> query = _context.ConseillersPersonnels.Where((ConseillersPersonnels cp) => (int?)cp.CpActif == (int?)1 && cp.CpNegociateur && (cp.CpStatut == "Agent commercial" || cp.CpStatut == "Associé")).AsNoTracking();
			SelectResult<ConseillersPersonnels> res = await EFHelper<ConseillersPersonnels>.Select(query, where, orderby, take, skip, select);
			SelectResult<Negociateur> nres = new SelectResult<Negociateur>
			{
				Total = res.Total,
				Items = new Negociateur[res.Items.Length]
			};
			for (int i = 0; i < res.Items.Length; i++)
			{
				Negociateur neg = new Negociateur();
				EFHelper<ConseillersPersonnels>.Copy(res.Items[i], neg);
				nres.Items[i] = neg;
			}
			string ids = string.Join(", ", res.Items.Select((ConseillersPersonnels r) => r.CpRefConseiller));
			if (ids.Length > 0)
			{
				using DbConnection c = _context.Database.GetDbConnection();
				c.Open();
				using DbCommand cmd = c.CreateCommand();
				cmd.CommandText = "\r\nSELECT cp.CP_RefConseiller,\r\n\r\n(SELECT COUNT(*) FROM contacts_recherche cr left JOIN formulaires f  ON cr.C_RefFormulaire=f.F_Ref\r\nWHERE cr.C_Negociateur=cp.CP_Login and ((f.F_RefNegociateur=cp.CP_RefConseiller AND f.F_Statut IN (1,2,3)) OR cr.C_RefFormulaire IS NULL) AND cr.C_Date_Creation>=CURDATE()) NbFormsDuJour,\r\n\r\n(SELECT COUNT(*) FROM contacts_recherche cr left JOIN formulaires f  ON cr.C_RefFormulaire=f.F_Ref\r\nWHERE cr.C_Negociateur=cp.CP_Login and ((f.F_RefNegociateur=cp.CP_RefConseiller AND f.F_Statut IN (1,2,3)) OR cr.C_RefFormulaire IS NULL) AND cr.C_Date_Creation < CURDATE() AND cr.C_Date_Creation>=DATE_ADD(CURDATE(), INTERVAL -30 DAY)) NbFormsEnRetard,\r\n\r\n(SELECT COUNT(*) FROM taches t\r\nINNER JOIN contacts_recherche cr ON cr.C_RefContact=t.T_Ref_Contact\r\nWHERE t.T_Qui=cp.CP_Login AND t.T_Etat='' AND t.T_Date_Realisation=CURDATE() AND cr.C_Statut IN ('PROSPECT ACTIF', 'PROSPECT MORT')) NbTachesDuJour,\r\n\r\n(SELECT COUNT(*) FROM taches t \r\nINNER JOIN contacts_recherche cr ON cr.C_RefContact=t.T_Ref_Contact\r\nWHERE t.T_Qui=cp.CP_Login AND t.T_Etat='' AND t.T_Date_Realisation<CURDATE() AND cr.C_Statut IN ('PROSPECT ACTIF', 'PROSPECT MORT')) NbTachesEnRetard\r\n\r\n FROM conseillers_personnels cp\r\n WHERE cp.CP_RefConseiller IN (" + ids + ")";
				using DbDataReader reader = cmd.ExecuteReader();
				while (reader.Read())
				{
					int refId = reader.GetInt32(0);
					Negociateur neg2 = nres.Items.Single((Negociateur negociateur) => negociateur.CpRefConseiller == refId);
					neg2.NbFormsDuJour = reader.GetInt32(1);
					neg2.NbFormsEnRetard = reader.GetInt32(2);
					neg2.NbTachesDuJour = reader.GetInt32(3);
					neg2.NbTachesEnRetard = reader.GetInt32(4);
				}
			}
			return nres;
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			return BadRequest(ex2.ToString());
		}
	}

	[HttpGet("{id}")]
	public async Task<ActionResult<ConseillersPersonnels>> GetConseillersPersonnels(uint id)
	{
		ConseillersPersonnels cp = await _context.ConseillersPersonnels.AsNoTracking().FirstOrDefaultAsync((ConseillersPersonnels e) => e.CpRefConseiller == id);
		if (cp == null)
		{
			return NotFound();
		}
		EncodingHelper.FixEncodingInStringProperties(cp);
		if (!IsAdmin)
		{
			StripForNonAdmin(cp, cp.CpRefConseiller == this.GetUserId());
		}
		return cp;
	}

	[HttpPut("alerte-agenda")]
	public async Task<IActionResult> PutOwnAlerteAgenda([FromBody] AlerteAgendaRequest body)
	{
		if (body?.CpAlerteAgenda is not bool checkedByDefault)
		{
			return BadRequest();
		}
		bool hasClaim = User.TryGetId(out int userId);
		if (AlerteAgendaPreference.OwnRow(hasClaim, userId) is not uint rowId)
		{
			return Unauthorized();
		}
		int target = (int)rowId;
		int flag = AlerteAgendaPreference.ToStoredFlag(checkedByDefault);
		int updated = await _context.Database.ExecuteSqlInterpolatedAsync($"UPDATE conseillers_personnels SET CP_AlerteAgenda = {flag} WHERE CP_RefConseiller = {target}");
		if (updated == 0)
		{
			return NotFound();
		}
		return Ok(new
		{
			cpAlerteAgenda = checkedByDefault
		});
	}

	[Authorize(Roles = "Admin")]
	[HttpPut("{id:int}/alerte-agenda")]
	public async Task<IActionResult> PutConseillerAlerteAgenda(int id, [FromBody] AlerteAgendaRequest body)
	{
		if (body?.CpAlerteAgenda is not bool checkedByDefault)
		{
			return BadRequest();
		}
		bool hasClaim = User.TryGetId(out int userId);
		if (AlerteAgendaPreference.EditableRow(hasClaim, userId, IsAdmin, id) is not uint rowId)
		{
			return Unauthorized();
		}
		int target = (int)rowId;
		int flag = AlerteAgendaPreference.ToStoredFlag(checkedByDefault);
		int updated = await _context.Database.ExecuteSqlInterpolatedAsync($"UPDATE conseillers_personnels SET CP_AlerteAgenda = {flag} WHERE CP_RefConseiller = {target}");
		if (updated == 0)
		{
			return NotFound();
		}
		return Ok(new
		{
			cpAlerteAgenda = checkedByDefault
		});
	}

	[Authorize(Roles = "Admin")]
	[HttpPut("{id}")]
	public async Task<IActionResult> PutConseillersPersonnels(uint id, ConseillersPersonnels conseillersPersonnels)
	{
		if (id != conseillersPersonnels.CpRefConseiller)
		{
			return BadRequest();
		}
		ConseillersPersonnels stored = await _context.ConseillersPersonnels.AsNoTracking().FirstOrDefaultAsync((ConseillersPersonnels e) => e.CpRefConseiller == id);
		if (stored == null)
		{
			return NotFound();
		}
		KeepOmittedWebCopy(conseillersPersonnels, stored);
		if (string.IsNullOrWhiteSpace(conseillersPersonnels.CpOrigine))
		{
			conseillersPersonnels.CpOrigine = null;
		}
		_context.Entry(conseillersPersonnels).State = EntityState.Modified;
		_context.Entry(conseillersPersonnels).Property(x => x.CpMotDePasse).IsModified = false;
		// Le portrait ne passe que par POST/DELETE …/photo.
		_context.Entry(conseillersPersonnels).Property(x => x.CpPhoto).IsModified = false;
		// Le lien Cal est posé hors fiche : un enregistrement ne doit pas l'effacer.
		_context.Entry(conseillersPersonnels).Property(x => x.CpCalendrierCal).IsModified = false;
		// La préférence d'agenda ne passe que par PUT …/alerte-agenda, jamais par la fiche.
		_context.Entry(conseillersPersonnels).Property(x => x.CpAlerteAgenda).IsModified = false;
		try
		{
			await _context.SaveChangesAsync();
		}
		catch (DbUpdateConcurrencyException)
		{
			if (!ConseillersPersonnelsExists(id))
			{
				return NotFound();
			}
			throw;
		}
		await _publicPages.PublishProfileChangesAsync(stored, conseillersPersonnels, HttpContext.RequestAborted);
		return NoContent();
	}

	[HttpGet("{id}/acces-mobile/statut")]
	[Authorize(Roles = "Admin")]
	public async Task<IActionResult> GetMobileAccessStatus(uint id)
	{
		ConseillersPersonnels cp = await _context.ConseillersPersonnels
			.AsNoTracking()
			.FirstOrDefaultAsync((ConseillersPersonnels e) => e.CpRefConseiller == id, HttpContext.RequestAborted);
		if (cp == null)
		{
			return NotFound();
		}
		bool eligible = FirebaseMobileAccessLookup.IsAgentCommercialActif(cp.CpStatut, cp.CpActif)
			&& FirebaseMobileAccessLookup.IsPerleRareMailbox(cp.CpMel);
		if (!eligible)
		{
			return Ok(new { eligible = false, exists = false });
		}
		bool? exists = _firebaseMobileAccess == null
			? null
			: await _firebaseMobileAccess.EmailExistsAsync(cp.CpMel, HttpContext.RequestAborted);
		return Ok(new { eligible = true, exists });
	}

	[HttpPost("{id}/photo")]
	[Authorize(Roles = "Admin")]
	public async Task<IActionResult> SetPhoto(uint id, ConseillerPhotoRequest request)
	{
		try
		{
			string storedPath = request?.Path;
			ConseillerPhotoResult result = string.IsNullOrWhiteSpace(storedPath)
				? await _photo.ExecuteSet(id, request?.Url, HttpContext.RequestAborted)
				: await _photo.ExecuteAdopt(id, storedPath, HttpContext.RequestAborted);
			return Ok(result);
		}
		catch (InvalidOperationException ex)
		{
			return BadRequest(new { errors = ex.Message });
		}
	}

	[HttpDelete("{id}/photo")]
	[Authorize(Roles = "Admin")]
	public async Task<IActionResult> ClearPhoto(uint id)
	{
		try
		{
			await _photo.ExecuteClear(id, HttpContext.RequestAborted);
			return NoContent();
		}
		catch (InvalidOperationException ex)
		{
			return BadRequest(new { errors = ex.Message });
		}
	}

	[Authorize(Roles = "Admin")]
	[HttpPost]
	public async Task<ActionResult<ConseillersPersonnels>> PostConseillersPersonnels(ConseillersPersonnels conseillersPersonnels)
	{
		try
		{
			ConseillersPersonnels conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpAdresse == null)
			{
				conseillersPersonnels2.CpAdresse = "";
			}
			conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpMandat == null)
			{
				conseillersPersonnels2.CpMandat = "";
			}
			conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpMelPerso == null)
			{
				conseillersPersonnels2.CpMelPerso = "";
			}
			conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpPhoto == null)
			{
				conseillersPersonnels2.CpPhoto = "";
			}
			conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpPieceIdentite == null)
			{
				conseillersPersonnels2.CpPieceIdentite = "";
			}
			conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpRsac == null)
			{
				conseillersPersonnels2.CpRsac = "";
			}
			conseillersPersonnels2 = conseillersPersonnels;
			if (conseillersPersonnels2.CpVille == null)
			{
				conseillersPersonnels2.CpVille = "";
			}
			if (string.IsNullOrWhiteSpace(conseillersPersonnels.CpOrigine))
			{
				conseillersPersonnels.CpOrigine = null;
			}
			conseillersPersonnels.CpAlerteAgenda = AlerteAgendaPreference.ValueOnCreate();
			bool candidat = string.Equals((conseillersPersonnels.CpStatut ?? "").Trim(), "Candidat", StringComparison.OrdinalIgnoreCase);
			if (candidat)
			{
				FormulaireCandidatAttribution.MarkNotStaff(conseillersPersonnels);
			}
			_context.ConseillersPersonnels.Add(conseillersPersonnels);
			await _context.SaveChangesAsync();
			if (candidat)
			{
				await _context.Database.ExecuteSqlRawAsync(FormulaireCandidatAttribution.PersistOffFlagsSql, conseillersPersonnels.CpRefConseiller);
			}
			return CreatedAtAction("GetConseillersPersonnels", new
			{
				id = conseillersPersonnels.CpRefConseiller
			}, conseillersPersonnels);
		}
		catch (Exception ex)
		{
			Exception ex2 = ex;
			return BadRequest(ex2.ToString());
		}
	}

	[Authorize(Roles = "Admin")]
	[HttpDelete("{id}")]
	public async Task<ActionResult<ConseillersPersonnels>> DeleteConseillersPersonnels(uint id)
	{
		ConseillersPersonnels conseillersPersonnels = await _context.ConseillersPersonnels.FindAsync(id);
		if (conseillersPersonnels == null)
		{
			return NotFound();
		}
		_context.ConseillersPersonnels.Remove(conseillersPersonnels);
		await _context.SaveChangesAsync();
		return conseillersPersonnels;
	}

	private bool ConseillersPersonnelsExists(uint id)
	{
		return _context.ConseillersPersonnels.Any((ConseillersPersonnels e) => e.CpRefConseiller == id);
	}
}

public sealed class AlerteAgendaRequest
{
	public bool? CpAlerteAgenda { get; set; }
}
