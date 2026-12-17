using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Reseaux;
using ApiPerleRare.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ApiPerleRare.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize(Roles = "Admin")]
public class ReseauxSociauxController : ControllerBase
{
	public class ModeleBody
	{
		public bool Actif { get; set; }

		public string Type { get; set; }

		public string Titre { get; set; }

		public string Contenu { get; set; }
	}

	public class QuotaBody
	{
		public int Quota { get; set; }

		public int Solde { get; set; }
	}

	public class SolliciterBody
	{
		public string PostId { get; set; }

		public string Reseau { get; set; }

		public uint RefConseiller { get; set; }

		public string Type { get; set; }
	}

	private static int _refreshing;

	private readonly ApplicationDbContext _context;

	private readonly IConfiguration _configuration;

	private readonly IServiceScopeFactory _scopes;

	private readonly ILogger<ReseauxSociauxController> _logger;

	public ReseauxSociauxController(ApplicationDbContext context, IConfiguration configuration, IServiceScopeFactory scopes, ILogger<ReseauxSociauxController> logger)
	{
		_context = context;
		_configuration = configuration;
		_scopes = scopes;
		_logger = logger;
	}

	[HttpGet]
	public async Task<IActionResult> Tableau()
	{
		if (!await ReseauxQuotaStore.SchemaReady(_context, HttpContext.RequestAborted))
		{
			return StatusCode(503, new { message = "Les tables réseaux ne sont pas encore créées." });
		}
		DateTime paris = ParisNow();
		await ReseauxQuotaReset.ApplyAsync(_context, paris, HttpContext.RequestAborted);
		await EnsureModeles(HttpContext.RequestAborted);
		List<ReseauxConseillerRow> rows = await ReseauxQuotaStore.ListActifs(_context, HttpContext.RequestAborted);
		DateTime depuis = paris.Date.AddDays(1 - ReseauxSociauxLogic.JoursVolume);
		var envois = await _context.SollicitationsReseaux.AsNoTracking()
			.Where((SollicitationsReseaux s) => s.SrDateEnvoi >= depuis)
			.Select((SollicitationsReseaux s) => new { s.SrRefConseiller, s.SrDateEnvoi })
			.ToListAsync(HttpContext.RequestAborted);
		var picks = new List<ReseauEnvoiJour>(envois.Count);
		foreach (var envoi in envois)
		{
			picks.Add(new ReseauEnvoiJour { Ref = envoi.SrRefConseiller, DateEnvoi = envoi.SrDateEnvoi });
		}
		Dictionary<uint, int[]> volumes = ReseauxSociauxLogic.VolumesParJour(picks, paris);
		var conseillers = rows.Select((ReseauxConseillerRow cp) => new
		{
			refConseiller = cp.Ref,
			prenom = cp.Prenom,
			nom = cp.Nom,
			tel = cp.Tel,
			quota = cp.Quota,
			solde = cp.Solde,
			photo = cp.Photo,
			instagram = ReseauxSociauxLogic.InstagramCompte(cp.Instagram),
			linkedin = ReseauxSociauxLogic.LinkedInCompte(cp.LinkedIn),
			jours = ReseauxSociauxLogic.JoursDe(volumes, cp.Ref)
		}).ToList();
		var paireRows = await _context.SollicitationsReseaux.AsNoTracking()
			.Select((SollicitationsReseaux s) => new
			{
				s.SrPostId,
				s.SrReseau,
				s.SrRefConseiller,
				s.SrType,
				s.SrDateEnvoi
			})
			.ToListAsync(HttpContext.RequestAborted);
		var paires = paireRows.Select((row) => new
		{
			postId = row.SrPostId,
			reseau = row.SrReseau,
			refConseiller = row.SrRefConseiller,
			type = row.SrType,
			dateEnvoi = row.SrDateEnvoi.ToString("yyyy-MM-ddTHH:mm:ss")
		}).ToList();
		DateTime depuisFenetre = ReseauxSociauxLogic.FenetreDepuis(paris);
		List<SollicitationsReseaux> sent = await _context.SollicitationsReseaux.AsNoTracking()
			.Where((SollicitationsReseaux s) => s.SrDateEnvoi >= depuisFenetre)
			.OrderByDescending((SollicitationsReseaux s) => s.SrDateEnvoi)
			.ThenByDescending((SollicitationsReseaux s) => s.SrId)
			.ToListAsync(HttpContext.RequestAborted);
		var people = new Dictionary<uint, (string Prenom, string Nom)>();
		uint[] refs = sent.Select((SollicitationsReseaux s) => s.SrRefConseiller).Distinct().ToArray();
		if (refs.Length > 0)
		{
			var foundPeople = await _context.ConseillersPersonnels.AsNoTracking()
				.Where((ConseillersPersonnels c) => refs.Contains(c.CpRefConseiller))
				.Select((ConseillersPersonnels c) => new { c.CpRefConseiller, c.CpPrenom, c.CpNomFamille })
				.ToListAsync(HttpContext.RequestAborted);
			foreach (var person in foundPeople)
			{
				people[person.CpRefConseiller] = (person.CpPrenom, person.CpNomFamille);
			}
		}
		var urls = new Dictionary<string, string>(StringComparer.Ordinal);
		string[] postIds = sent.Select((SollicitationsReseaux s) => s.SrPostId).Distinct().ToArray();
		if (postIds.Length > 0)
		{
			var foundPosts = await _context.PublicationsReseaux.AsNoTracking()
				.Where((PublicationsReseaux p) => postIds.Contains(p.PubPostId))
				.Select((PublicationsReseaux p) => new { p.PubPostId, p.PubReseau, p.PubUrl })
				.ToListAsync(HttpContext.RequestAborted);
			foreach (var publication in foundPosts)
			{
				urls[publication.PubReseau + "\n" + publication.PubPostId] = publication.PubUrl;
			}
		}
		var sollicitations = sent
			.Select((SollicitationsReseaux s) =>
			{
				people.TryGetValue(s.SrRefConseiller, out (string Prenom, string Nom) person);
				urls.TryGetValue(s.SrReseau + "\n" + s.SrPostId, out string url);
				return new
				{
					id = s.SrId,
					postId = s.SrPostId,
					reseau = s.SrReseau,
					refConseiller = s.SrRefConseiller,
					prenom = person.Prenom ?? string.Empty,
					nom = person.Nom ?? string.Empty,
					type = s.SrType,
					url = url ?? string.Empty,
					datePublication = s.SrDatePublication.ToString("yyyy-MM-ddTHH:mm:ss"),
					dateEnvoi = s.SrDateEnvoi.ToString("yyyy-MM-ddTHH:mm:ss"),
					datePublicationLabel = ReseauxSociauxLogic.FormatParis(s.SrDatePublication),
					dateEnvoiLabel = ReseauxSociauxLogic.FormatParis(s.SrDateEnvoi)
				};
			})
			.ToList();
		var modeles = await _context.ModelesReseaux.AsNoTracking()
			.OrderBy((ModelesReseaux m) => m.MrId)
			.Select((ModelesReseaux m) => new
			{
				id = m.MrId,
				actif = m.MrActif,
				type = m.MrType,
				titre = m.MrTitre,
				contenu = m.MrContenu
			})
			.ToListAsync(HttpContext.RequestAborted);
		return Ok(new
		{
			conseillers,
			paires,
			sollicitations,
			modeles
		});
	}

	[HttpGet("Solde")]
	public async Task<IActionResult> Solde()
	{
		if (!await ReseauxQuotaStore.SchemaReady(_context, HttpContext.RequestAborted))
		{
			return StatusCode(503, new { message = "Les tables réseaux ne sont pas encore créées." });
		}
		List<ReseauxConseillerRow> rows = await ReseauxQuotaStore.ListActifs(_context, HttpContext.RequestAborted);
		return Ok(new { solde = ReseauxSociauxLogic.SoldeRestant(rows.Select((ReseauxConseillerRow row) => row.Solde)) });
	}

	[HttpGet("Posts")]
	public async Task<IActionResult> Posts([FromQuery] bool refresh = false)
	{
		CancellationToken cancellationToken = HttpContext.RequestAborted;
		if (!await ReseauxQuotaStore.SchemaReady(_context, cancellationToken))
		{
			return StatusCode(503, new { message = "Les tables réseaux ne sont pas encore créées." });
		}
		List<PublicationsReseaux> rows = await LoadPosts(cancellationToken);
		int stamp = await SyncStamp(cancellationToken);
		int nowUnix = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		bool stale = ReseauxSociauxLogic.SyncIsStale(stamp, nowUnix);
		string warning = string.Empty;
		if (refresh || rows.Count == 0)
		{
			warning = await ReseauxPostsSync.RefreshAsync(_context, _configuration, cancellationToken) ?? string.Empty;
			rows = await LoadPosts(cancellationToken);
		}
		else if (stale)
		{
			RefreshInBackground();
		}
		var engagement = await ReseauxEngagementStore.LoadAsync(_context, cancellationToken);
		rows = await CompleterPostsSeptJours(rows, engagement, cancellationToken);
		var posts = rows
			.OrderByDescending((PublicationsReseaux row) => row.PubDatePublication)
			.Select((PublicationsReseaux row) =>
			{
				ReseauEngagement eng = ReseauxEngagementStore.Of(engagement, row.PubReseau, row.PubPostId);
				ReseauReactions reactions = ReseauxSociauxLogic.ReadReactions(eng.Reactions);
				return new
				{
					id = row.PubPostId,
					reseau = row.PubReseau,
					url = row.PubUrl,
					vignette = row.PubVignette,
					texte = row.PubTexte,
					datePublication = row.PubDatePublication.ToString("yyyy-MM-ddTHH:mm:ss"),
					dateLabel = ReseauxSociauxLogic.FormatParis(row.PubDatePublication),
					likes = eng.Likes,
					commentaires = eng.Commentaires,
					likeurs = ReseauxSociauxLogic.SplitNames(eng.Likeurs),
					constats = new
					{
						likes = reactions.Likes.Select((ReseauConstat item) => new { compte = item.Compte, date = item.Date ?? string.Empty }),
						commentaires = reactions.Commentaires.Select((ReseauConstat item) => new { compte = item.Compte, date = item.Date ?? string.Empty })
					}
				};
			})
			.ToList();
		return Ok(new
		{
			posts,
			warning
		});
	}

	[HttpPut("Modeles/{id:int}")]
	public async Task<IActionResult> SauverModele(int id, [FromBody] ModeleBody body)
	{
		if (id <= 0 || body == null || !ReseauxSociauxLogic.IsType((body.Type ?? string.Empty).Trim()))
		{
			return BadRequest(new { message = "Le type doit être Like ou Commentaire." });
		}
		string titre = (body.Titre ?? string.Empty).Trim();
		string contenu = body.Contenu ?? string.Empty;
		if (titre.Length == 0 || titre.Length > 120 || contenu.Trim().Length == 0 || contenu.Length > 4000)
		{
			return BadRequest(new { message = "Le titre et le contenu du modèle sont requis." });
		}
		uint modeleId = (uint)id;
		ModelesReseaux row = await _context.ModelesReseaux.FirstOrDefaultAsync((ModelesReseaux m) => m.MrId == modeleId, HttpContext.RequestAborted);
		if (row == null)
		{
			return NotFound(new { message = "Modèle introuvable." });
		}
		row.MrActif = body.Actif;
		row.MrType = body.Type.Trim();
		row.MrTitre = titre;
		row.MrContenu = contenu.Trim();
		await _context.SaveChangesAsync(HttpContext.RequestAborted);
		return Ok(new
		{
			id = row.MrId,
			actif = row.MrActif,
			type = row.MrType,
			titre = row.MrTitre,
			contenu = row.MrContenu
		});
	}

	[HttpPut("Conseillers/{id:int}")]
	public async Task<IActionResult> SauverQuota(int id, [FromBody] QuotaBody body)
	{
		if (!ReseauxSociauxLogic.IsConseillerId(id) || body == null)
		{
			return BadRequest(new { message = "Quota manquant." });
		}
		uint conseillerId = (uint)id;
		ReseauxConseillerRow row = await ReseauxQuotaStore.ReadActif(_context, conseillerId, HttpContext.RequestAborted);
		if (row == null)
		{
			return NotFound(new { message = "Conseiller actif introuvable." });
		}
		(int quota, int solde) = ReseauxSociauxLogic.ApplyQuotaEdit(row.Quota, row.Solde, body.Quota, body.Solde);
		bool saved = await ReseauxQuotaStore.Save(_context, conseillerId, quota, solde, HttpContext.RequestAborted);
		if (!saved)
		{
			return NotFound(new { message = "Conseiller actif introuvable." });
		}
		return Ok(new
		{
			refConseiller = conseillerId,
			quota,
			solde
		});
	}

	[HttpPost("Solliciter")]
	public async Task<IActionResult> Solliciter([FromBody] SolliciterBody body)
	{
		if (body == null || !ReseauxSociauxLogic.IsType((body.Type ?? string.Empty).Trim()) || !ReseauxSociauxLogic.IsReseau((body.Reseau ?? string.Empty).Trim()))
		{
			return BadRequest(new { message = "Publication ou type de sollicitation invalide." });
		}
		string reseau = body.Reseau.Trim();
		string postId = (body.PostId ?? string.Empty).Trim();
		string type = body.Type.Trim();
		CancellationToken cancellationToken = HttpContext.RequestAborted;
		PublicationsReseaux post = await _context.PublicationsReseaux.AsNoTracking().FirstOrDefaultAsync(
			(PublicationsReseaux p) => p.PubReseau == reseau && p.PubPostId == postId,
			cancellationToken);
		if (post == null)
		{
			return NotFound(new { message = "Publication introuvable." });
		}
		ReseauxConseillerRow conseiller = await ReseauxQuotaStore.ReadActif(_context, body.RefConseiller, cancellationToken);
		if (conseiller == null)
		{
			return NotFound(new { message = "Conseiller actif introuvable." });
		}
		bool already = await _context.SollicitationsReseaux.AsNoTracking().AnyAsync(
			(SollicitationsReseaux s) => s.SrReseau == reseau && s.SrPostId == postId && s.SrRefConseiller == body.RefConseiller,
			cancellationToken);
		if (already || conseiller.Solde <= 0)
		{
			return Conflict(new
			{
				message = already
					? "Ce conseiller a déjà été sollicité pour cette publication."
					: "Ce conseiller n'a plus de sollicitation disponible cette semaine."
			});
		}
		ModelesReseaux modele = await _context.ModelesReseaux.AsNoTracking()
			.Where((ModelesReseaux m) => m.MrActif && m.MrType == type)
			.OrderBy((ModelesReseaux m) => m.MrId)
			.FirstOrDefaultAsync(cancellationToken);
		if (modele == null)
		{
			return Conflict(new { message = "Aucun modèle actif pour ce type de message." });
		}
		string message = ReseauxSociauxLogic.ApplyTemplate(modele.MrContenu, conseiller.Prenom, conseiller.Nom, post.PubUrl);
		await using var tx = await _context.Database.BeginTransactionAsync(cancellationToken);
		int decremented = await _context.Database.ExecuteSqlRawAsync(
			"UPDATE conseillers_personnels SET CP_Solde_Quota = CP_Solde_Quota - 1 WHERE CP_RefConseiller = {0} AND " + ReseauxSociauxLogic.ConseillerActifPredicate + " AND CP_Solde_Quota > 0",
			new object[] { body.RefConseiller },
			cancellationToken);
		if (decremented != 1)
		{
			await tx.RollbackAsync(cancellationToken);
			return Conflict(new { message = "Ce conseiller n'a plus de sollicitation disponible cette semaine." });
		}
		_context.SollicitationsReseaux.Add(new SollicitationsReseaux
		{
			SrPostId = post.PubPostId,
			SrReseau = post.PubReseau,
			SrRefConseiller = conseiller.Ref,
			SrDatePublication = post.PubDatePublication,
			SrDateEnvoi = ParisNow(),
			SrType = type
		});
		try
		{
			await _context.SaveChangesAsync(cancellationToken);
			await tx.CommitAsync(cancellationToken);
		}
		catch (DbUpdateException)
		{
			await tx.RollbackAsync(cancellationToken);
			return Conflict(new { message = "Ce conseiller a déjà été sollicité pour cette publication." });
		}
		return Ok(new
		{
			message,
			telephone = conseiller.Tel,
			solde = conseiller.Solde - 1,
			refConseiller = conseiller.Ref,
			postId = post.PubPostId,
			reseau = post.PubReseau
		});
	}

	private async Task EnsureModeles(CancellationToken cancellationToken)
	{
		if (await _context.ModelesReseaux.AnyAsync(cancellationToken))
		{
			return;
		}
		_context.ModelesReseaux.Add(new ModelesReseaux
		{
			MrActif = true,
			MrType = ReseauxSociauxLogic.Like,
			MrTitre = "Like",
			MrContenu = ReseauxSociauxLogic.DefaultLikeContenu()
		});
		_context.ModelesReseaux.Add(new ModelesReseaux
		{
			MrActif = true,
			MrType = ReseauxSociauxLogic.Commentaire,
			MrTitre = "Commentaire",
			MrContenu = ReseauxSociauxLogic.DefaultCommentaireContenu()
		});
		await _context.SaveChangesAsync(cancellationToken);
	}

	/// <summary>
	/// Les 6 cartes restent les plus récentes. Le tableau des 7 jours a aussi besoin
	/// des posts sollicités cette semaine et de ceux dont un like ou un commentaire est daté dans la fenêtre.
	/// </summary>
	private async Task<List<PublicationsReseaux>> CompleterPostsSeptJours(
		List<PublicationsReseaux> recent,
		IReadOnlyDictionary<string, ReseauEngagement> engagement,
		CancellationToken cancellationToken)
	{
		var rows = recent ?? new List<PublicationsReseaux>();
		DateTime paris = ParisNow();
		DateTime depuis = paris.Date.AddDays(1 - ReseauxSociauxLogic.JoursVolume);
		var keys = new HashSet<string>(StringComparer.Ordinal);
		foreach (PublicationsReseaux row in rows)
		{
			keys.Add(ReseauxEngagementStore.Key(row.PubReseau, row.PubPostId));
		}
		var wanted = new List<(string Reseau, string Id)>();
		void Want(string reseau, string id)
		{
			if (string.IsNullOrWhiteSpace(reseau) || string.IsNullOrWhiteSpace(id))
			{
				return;
			}
			string key = ReseauxEngagementStore.Key(reseau, id);
			if (!keys.Add(key))
			{
				return;
			}
			wanted.Add((reseau, id));
		}
		var solicited = await _context.SollicitationsReseaux.AsNoTracking()
			.Where((SollicitationsReseaux s) => s.SrDateEnvoi >= depuis)
			.Select((SollicitationsReseaux s) => new { s.SrPostId, s.SrReseau })
			.ToListAsync(cancellationToken);
		foreach (var item in solicited)
		{
			Want(item.SrReseau, item.SrPostId);
		}
		if (engagement != null)
		{
			foreach (KeyValuePair<string, ReseauEngagement> pair in engagement)
			{
				if (pair.Value == null || !ReseauxSociauxLogic.ReactionsDansSeptJours(pair.Value.Reactions, paris))
				{
					continue;
				}
				int cut = pair.Key.IndexOf('\n');
				if (cut <= 0 || cut >= pair.Key.Length - 1)
				{
					continue;
				}
				Want(pair.Key.Substring(0, cut), pair.Key.Substring(cut + 1));
			}
		}
		if (wanted.Count == 0)
		{
			return rows;
		}
		string[] ids = wanted.Select((item) => item.Id).Distinct(StringComparer.Ordinal).ToArray();
		List<PublicationsReseaux> found = await _context.PublicationsReseaux.AsNoTracking()
			.Where((PublicationsReseaux p) => ids.Contains(p.PubPostId))
			.ToListAsync(cancellationToken);
		var keep = new HashSet<string>(wanted.Select((item) => ReseauxEngagementStore.Key(item.Reseau, item.Id)), StringComparer.Ordinal);
		foreach (PublicationsReseaux row in found)
		{
			if (keep.Contains(ReseauxEngagementStore.Key(row.PubReseau, row.PubPostId)))
			{
				rows.Add(row);
			}
		}
		return rows;
	}

	private async Task<List<PublicationsReseaux>> LoadPosts(CancellationToken cancellationToken)
	{
		return await _context.PublicationsReseaux.AsNoTracking()
			.OrderByDescending((PublicationsReseaux p) => p.PubDatePublication)
			.Take(30)
			.ToListAsync(cancellationToken);
	}

	private async Task<int> SyncStamp(CancellationToken cancellationToken)
	{
		AdminVersions row = await _context.AdminVersions.AsNoTracking()
			.FirstOrDefaultAsync((AdminVersions v) => v.AvParamName == ReseauxSociauxLogic.SyncParam, cancellationToken);
		return row?.AvVersion ?? 0;
	}

	private void RefreshInBackground()
	{
		if (Interlocked.Exchange(ref _refreshing, 1) == 1)
		{
			return;
		}
		_ = Task.Run(async () =>
		{
			try
			{
				using IServiceScope scope = _scopes.CreateScope();
				var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
				var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
				await ReseauxPostsSync.RefreshAsync(db, configuration, CancellationToken.None);
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Reseaux posts");
			}
			finally
			{
				Interlocked.Exchange(ref _refreshing, 0);
			}
		});
	}

	private static DateTime ParisNow()
	{
		return ReseauxSociauxLogic.ToParisUnspecified(DateTime.UtcNow, ReseauxSociauxLogic.ParisTimeZone());
	}
}
