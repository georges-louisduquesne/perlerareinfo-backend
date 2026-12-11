using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ApiPerleRare.Application.Doublons;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using ApiPerleRare.ScheduledTasks;
using ApiPerleRare.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace ApiPerleRare.Controllers;

/// <summary>
/// Outil Admin (Lot 3) de revue côte à côte des paires de biens étonnamment dédoublonnées :
/// - GET /api/DoublonReviews/next : retourne la prochaine paire suspecte non encore revue + compteurs.
/// - POST /api/DoublonReviews/decide : enregistre "confirmed" (doublon) ou "rejected" (pas doublon,
///   délie P_DoublonPropertyId et bloque tout re-lien ultérieur par YanportDailyMaintenance).
/// </summary>
[Route("api/[controller]")]
[EnableCors]
[ApiController]
[Authorize(Roles = "Admin")]
public class DoublonReviewsController : ControllerBase
{
	public sealed class DecisionRequest
	{
		public string PropertyIdA { get; set; }

		public string PropertyIdB { get; set; }

		public string Decision { get; set; }

		public string Reason { get; set; }
	}

	public sealed class GroupDecisionRequest
	{
		public string GroupKey { get; set; }

		public string Decision { get; set; }

		public List<string> PropertyIds { get; set; }
	}

	public sealed class AutoPreviewRequest
	{
		public string Scope { get; set; }

		public string Rule { get; set; }

		public string Cp { get; set; }

		public string AddressQuery { get; set; }

		public int? Prix { get; set; }

		public int? MaxGroups { get; set; }
	}

	public sealed class AutoApplyGroupItem
	{
		public string MasterId { get; set; }

		public List<string> ToLinkIds { get; set; }

		public string ReasonCode { get; set; }
	}

	public sealed class AutoApplyRequest
	{
		public string Scope { get; set; }

		public List<AutoApplyGroupItem> Groups { get; set; }
	}

	public sealed class AutoUndoRequest
	{
		public string BatchId { get; set; }
	}

	private readonly ApplicationDbContext _context;

	public DoublonReviewsController(ApplicationDbContext context)
	{
		_context = context;
	}

	[HttpGet("next")]
	public async Task<IActionResult> GetNext([FromQuery] int skip = 0)
	{
		object payload = await BuildNextPayloadAsync(Math.Max(0, skip));
		return Ok(payload);
	}

	[HttpPost("decide")]
	public async Task<IActionResult> Decide([FromBody] DecisionRequest request)
	{
		if (request == null
			|| !DoublonReviewLogic.TryCanonicalizePair(request.PropertyIdA, request.PropertyIdB, out string idA, out string idB)
			|| !DoublonReviewLogic.TryNormalizeDecision(request.Decision, out string decision))
		{
			return BadRequest(new { error = "Paramètres invalides (propertyIdA, propertyIdB, decision='confirmed'|'rejected')." });
		}

		MySqlConnection conn = (MySqlConnection)_context.Database.GetDbConnection();
		if (conn.State != ConnectionState.Open)
		{
			await conn.OpenAsync();
		}

		string login = this.GetUserLogin() ?? "admin";
		DateTime parisNow = YanportDailyMaintenance.ToParisTime(DateTime.UtcNow);
		string reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
		if (reason != null && reason.Length > 120)
		{
			reason = reason.Substring(0, 120);
		}

		try
		{
			using MySqlTransaction tx = await conn.BeginTransactionAsync();
			try
			{
				using (MySqlCommand cmd = conn.CreateCommand())
				{
					cmd.Transaction = tx;
					cmd.CommandText = DoublonReviewLogic.UpsertReviewSql;
					cmd.Parameters.AddWithValue("@idA", idA);
					cmd.Parameters.AddWithValue("@idB", idB);
					cmd.Parameters.AddWithValue("@decision", decision);
					cmd.Parameters.AddWithValue("@reason", (object)reason ?? DBNull.Value);
					cmd.Parameters.AddWithValue("@reviewedBy", login);
					cmd.Parameters.AddWithValue("@reviewedAt", parisNow);
					await cmd.ExecuteNonQueryAsync();
				}

				if (decision == DoublonReviewLogic.DecisionRejected)
				{
					using MySqlCommand unlinkCmd = conn.CreateCommand();
					unlinkCmd.Transaction = tx;
					unlinkCmd.CommandText = DoublonReviewLogic.UnlinkRejectedPairSql;
					unlinkCmd.Parameters.AddWithValue("@idA", idA);
					unlinkCmd.Parameters.AddWithValue("@idB", idB);
					await unlinkCmd.ExecuteNonQueryAsync();
				}

				await tx.CommitAsync();
			}
			catch
			{
				await tx.RollbackAsync();
				throw;
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return StatusCode(503, new
			{
				error = "Table property_doublon_review absente : exécuter infra/ovh/sql/20261123-property-doublon-review.sql sur MariaDB."
			});
		}

		object next = await BuildNextPayloadAsync(0);
		return Ok(next);
	}

	/// <summary>
	/// Prochain groupe de biens publiés encore seuls (même CP, même prix, surface à 1 m², 3 biens ou plus).
	/// La file est réalimentée à 8 h et à 18 h, heure de Paris.
	/// </summary>
	[HttpGet("groups")]
	public async Task<IActionResult> GetGroups([FromQuery] int skip = 0)
	{
		MySqlConnection conn = await OpenAsync();
		try
		{
			DoublonCandidateStore.QueueSnapshot snap = DoublonCandidateStore.Read(conn, Math.Max(0, skip), rebuildIfDue: true);
			if (!snap.TableReady)
			{
				return Ok(new
				{
					remainingCount = 0,
					confirmedCount = 0,
					rejectedCount = 0,
					tableReady = false,
					currentIndex = 0,
					group = (object)null,
				});
			}
			return Ok(await BuildGroupPayloadAsync(snap));
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return Ok(new
			{
				remainingCount = 0,
				confirmedCount = 0,
				rejectedCount = 0,
				tableReady = false,
				currentIndex = 0,
				group = (object)null,
			});
		}
	}

	/// <summary>
	/// Regrouper écrit <c>P_DoublonPropertyId</c> (lu par le Métamoteur). Pas doublon enregistre le refus
	/// et laisse les biens séparés.
	/// </summary>
	[HttpPost("decide-group")]
	public async Task<IActionResult> DecideGroup([FromBody] GroupDecisionRequest request)
	{
		if (request == null || string.IsNullOrWhiteSpace(request.GroupKey)
			|| !DoublonReviewLogic.TryNormalizeDecision(request.Decision, out string decision))
		{
			return BadRequest(new { error = "Paramètres invalides (groupKey, decision='confirmed'|'rejected')." });
		}

		MySqlConnection conn = await OpenAsync();
		DoublonCandidateStore.QueueRow row;
		try
		{
			row = DoublonCandidateStore.FindPending(conn, request.GroupKey.Trim());
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return StatusCode(503, new
			{
				error = "Table property_doublon_candidat absente : exécuter infra/ovh/sql/20261202-property-doublon-candidat.sql sur MariaDB."
			});
		}
		if (row == null || row.PropertyIds.Count < DoublonCandidateLogic.MinGroupSize)
		{
			return BadRequest(new { error = "Ce groupe n'est plus dans la file." });
		}
		if (!DoublonCandidateLogic.TrySelection(row.PropertyIds, request.PropertyIds, out List<string> selected, out string selectError))
		{
			return BadRequest(new { error = selectError });
		}

		string login = this.GetUserLogin() ?? "admin";
		DateTime parisNow = YanportDailyMaintenance.ToParisTime(DateTime.UtcNow);
		List<Property> selectedProperties = await _context.Property.AsNoTracking()
			.Where((Property p) => selected.Contains(p.PPropertyId))
			.ToListAsync();
		Dictionary<string, Property> selectedById = new Dictionary<string, Property>(StringComparer.Ordinal);
		foreach (Property property in selectedProperties)
		{
			selectedById[property.PPropertyId] = property;
		}
		List<DoublonCandidateLogic.Listing> masterCandidates = new List<DoublonCandidateLogic.Listing>();
		foreach (string id in selected)
		{
			selectedById.TryGetValue(id, out Property property);
			masterCandidates.Add(new DoublonCandidateLogic.Listing(
				id,
				"",
				0,
				0,
				property?.PDateDebut,
				property?.PDateCreation));
		}
		string master = DoublonCandidateLogic.ChooseMasterId(masterCandidates);
		List<(string A, string B)> pairs = decision == DoublonReviewLogic.DecisionConfirmed
			? DoublonCandidateLogic.PairsWithin(selected)
			: DoublonCandidateLogic.PairsTouching(row.PropertyIds, selected);

		try
		{
			using MySqlTransaction tx = await conn.BeginTransactionAsync();
			try
			{
				foreach ((string leftId, string rightId) in pairs)
				{
					if (!DoublonReviewLogic.TryCanonicalizePair(leftId, rightId, out string idA, out string idB))
					{
						continue;
					}
					using MySqlCommand cmd = conn.CreateCommand();
					cmd.Transaction = tx;
					cmd.CommandText = DoublonReviewLogic.UpsertReviewSql;
					cmd.Parameters.AddWithValue("@idA", idA);
					cmd.Parameters.AddWithValue("@idB", idB);
					cmd.Parameters.AddWithValue("@decision", decision);
					cmd.Parameters.AddWithValue("@reason", DoublonCandidateLogic.ReviewReason);
					cmd.Parameters.AddWithValue("@reviewedBy", login);
					cmd.Parameters.AddWithValue("@reviewedAt", parisNow);
					await cmd.ExecuteNonQueryAsync();
				}

				if (decision == DoublonReviewLogic.DecisionConfirmed)
				{
					using MySqlCommand linkCmd = conn.CreateCommand();
					linkCmd.Transaction = tx;
					linkCmd.CommandText = @"
UPDATE property
SET P_DoublonPropertyId = @master
WHERE P_PropertyId = @id
  AND P_State = 1
  AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '')";
					MySqlParameter pMaster = linkCmd.Parameters.Add("@master", MySqlDbType.VarChar, 40);
					MySqlParameter pId = linkCmd.Parameters.Add("@id", MySqlDbType.VarChar, 40);
					pMaster.Value = master;
					foreach (string id in selected)
					{
						if (string.Equals(id, master, StringComparison.Ordinal))
						{
							continue;
						}
						pId.Value = id;
						await linkCmd.ExecuteNonQueryAsync();
					}
					foreach (string id in selected)
					{
						DoublonRepublicationLogic.LinkAround(conn, tx, id);
					}
				}

				DoublonCandidateStore.MarkDecided(conn, tx, row.GroupKey, decision, login, parisNow);
				DoublonCandidateStore.InsertPendingRemainder(
					conn,
					tx,
					row,
					DoublonCandidateLogic.ExceptIds(row.PropertyIds, selected),
					parisNow);
				await tx.CommitAsync();
				if (decision == "confirmed")
				{
					DoublonPublicationEnd.Propagate(conn);
				}
			}
			catch
			{
				await tx.RollbackAsync();
				throw;
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return StatusCode(503, new
			{
				error = "Table property_doublon_review absente : exécuter infra/ovh/sql/20261123-property-doublon-review.sql sur MariaDB."
			});
		}

		DoublonCandidateStore.QueueSnapshot snap = DoublonCandidateStore.Read(conn, 0, rebuildIfDue: false);
		return Ok(await BuildGroupPayloadAsync(snap));
	}

	/// <summary>
	/// Simulation à blanc du dédoublonnage automatique sécurisé (ne modifie rien en base).
	/// Sépare strictement les biens actifs des biens expirés.
	/// </summary>
	[HttpPost("auto-preview")]
	public async Task<IActionResult> AutoPreview([FromBody] AutoPreviewRequest request)
	{
		string rawScope = request?.Scope;
		string rawRule = request?.Rule;
		if (!DoublonAutoLogic.TryNormalizeScope(rawScope, out string scope)
			|| !DoublonAutoLogic.TryNormalizeRule(rawRule, out string rule))
		{
			return BadRequest(new { error = "Paramètres invalides (scope='active'|'expired', rule='strict'|'address_exact'|'all')." });
		}

		string cp = string.IsNullOrWhiteSpace(request?.Cp) ? null : request.Cp.Trim();
		string addressQuery = string.IsNullOrWhiteSpace(request?.AddressQuery) ? null : request.AddressQuery.Trim();
		int? prix = request?.Prix.HasValue == true && request.Prix.Value > 0 ? request.Prix.Value : null;
		int maxGroups = DoublonAutoLogic.ClampMaxGroups(request?.MaxGroups);

		MySqlConnection conn = await OpenAsync();
		HashSet<string> rejected = await LoadRejectedKeysAsync(conn, null);
		List<DoublonAutoLogic.Listing> listings = await LoadAutoCandidatesAsync(conn, scope, cp, addressQuery, prix, maxGroups);
		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(listings, scope, rule, rejected, maxGroups);
		List<object> recentBatches = await LoadRecentAutoBatchesAsync(conn);

		return Ok(new
		{
			scope = plan.Scope,
			rule = plan.Rule,
			totalCandidateGroups = plan.TotalCandidateGroups,
			totalLinksToCreate = plan.TotalLinksToCreate,
			returnedGroups = plan.Groups.Count,
			ruleCounts = new
			{
				sharedAd = plan.SharedAdCount,
				addressText = plan.AddressTextCount,
				addressExact = plan.AddressExactCount,
			},
			recentBatches,
			groups = plan.Groups.Select(g => new
			{
				groupKey = g.GroupKey,
				masterId = g.MasterId,
				toLinkIds = g.ToLinkIds,
				alreadyLinkedCount = g.AlreadyLinkedCount,
				reasonCode = g.ReasonCode,
				reasonLabel = g.ReasonLabel,
				confidence = g.Confidence,
				cp = g.Cp,
				adresse = g.Adresse,
				prix = g.Prix,
				surfaceMin = g.SurfaceMin,
				surfaceMax = g.SurfaceMax,
				members = g.Members.Select(m => new
				{
					propertyId = m.PropertyId,
					isMaster = m.IsMaster,
					alreadyLinked = m.AlreadyLinked,
					agencyName = m.AgencyName,
					prix = m.Prix,
					surface = m.Surface,
					nbPieces = m.NbPieces,
					nbChambres = m.NbChambres,
					etage = m.Etage,
					dateDebut = m.DateDebut,
					dateFin = m.DateFin,
					descriptionPreview = m.DescriptionPreview,
				}),
			}),
		});
	}

	/// <summary>
	/// Applique un lot prévisualisé dans une transaction unique, avec re-vérification stricte
	/// côté serveur de l'état (actif/expiré), des refus Admin et des liens existants.
	/// Chaque lien est tracé par un batchId permettant une annulation en un clic.
	/// </summary>
	[HttpPost("auto-apply")]
	public async Task<IActionResult> AutoApply([FromBody] AutoApplyRequest request)
	{
		if (request == null || !DoublonAutoLogic.TryNormalizeScope(request.Scope, out string scope)
			|| request.Groups == null || request.Groups.Count == 0)
		{
			return BadRequest(new { error = "Aucun groupe sélectionné à appliquer." });
		}

		List<(string MasterId, List<string> ToLinkIds, string ReasonCode)> cleanGroups = new List<(string, List<string>, string)>();
		HashSet<string> allIds = new HashSet<string>(StringComparer.Ordinal);
		int requestedLinks = 0;

		foreach (AutoApplyGroupItem item in request.Groups)
		{
			string master = item?.MasterId?.Trim();
			if (string.IsNullOrEmpty(master) || item.ToLinkIds == null || item.ToLinkIds.Count == 0)
			{
				continue;
			}
			List<string> children = item.ToLinkIds
				.Select(id => id?.Trim())
				.Where(id => !string.IsNullOrEmpty(id) && !string.Equals(id, master, StringComparison.Ordinal))
				.Distinct(StringComparer.Ordinal)
				.ToList();
			if (children.Count == 0)
			{
				continue;
			}
			requestedLinks += children.Count;
			if (requestedLinks > DoublonAutoLogic.MaxLinksPerApply)
			{
				return BadRequest(new { error = $"Plafond dépassé : maximum {DoublonAutoLogic.MaxLinksPerApply} liens par lot." });
			}
			allIds.Add(master);
			foreach (string c in children)
			{
				allIds.Add(c);
			}
			cleanGroups.Add((master, children, DoublonAutoLogic.NormalizeReasonCode(item.ReasonCode)));
		}

		if (cleanGroups.Count == 0)
		{
			return BadRequest(new { error = "Aucun lien valide à appliquer." });
		}

		MySqlConnection conn = await OpenAsync();
		string login = this.GetUserLogin() ?? "admin";
		DateTime parisNow = YanportDailyMaintenance.ToParisTime(DateTime.UtcNow);
		string batchId = DoublonAutoLogic.CreateBatchId(parisNow);

		int linkedCount = 0;
		int groupsApplied = 0;
		int skippedCount = 0;

		try
		{
			using MySqlTransaction tx = await conn.BeginTransactionAsync();
			try
			{
				HashSet<string> rejected = await LoadRejectedKeysAsync(conn, tx);
				Dictionary<string, (bool IsActive, string ParentId, bool HasChildren)> stateById =
					await LoadPropertyStatesAsync(conn, tx, allIds);

				string stateClause = scope == DoublonAutoLogic.ScopeActive
					? "P_State = 1 AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')"
					: "(P_State = 0 OR (P_DateFin IS NOT NULL AND P_DateFin >= '1000-01-01'))";

				using MySqlCommand linkCmd = conn.CreateCommand();
				linkCmd.Transaction = tx;
				linkCmd.CommandText = $@"
UPDATE property
SET P_DoublonPropertyId = @master
WHERE P_PropertyId = @id
  AND {stateClause}
  AND IFNULL(P_EstRattrapage, 0) <> 4
  AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '')";
				MySqlParameter pMaster = linkCmd.Parameters.Add("@master", MySqlDbType.VarChar, 40);
				MySqlParameter pId = linkCmd.Parameters.Add("@id", MySqlDbType.VarChar, 40);

				using MySqlCommand revCmd = conn.CreateCommand();
				revCmd.Transaction = tx;
				revCmd.CommandText = DoublonReviewLogic.UpsertReviewSql;
				MySqlParameter pRevA = revCmd.Parameters.Add("@idA", MySqlDbType.VarChar, 40);
				MySqlParameter pRevB = revCmd.Parameters.Add("@idB", MySqlDbType.VarChar, 40);
				revCmd.Parameters.AddWithValue("@decision", DoublonReviewLogic.DecisionConfirmed);
				MySqlParameter pRevReason = revCmd.Parameters.Add("@reason", MySqlDbType.VarChar, 120);
				revCmd.Parameters.AddWithValue("@reviewedBy", login);
				revCmd.Parameters.AddWithValue("@reviewedAt", parisNow);

				HashSet<string> alreadyLinkedInTx = new HashSet<string>(StringComparer.Ordinal);

				foreach ((string master, List<string> children, string reasonCode) in cleanGroups)
				{
					if (!stateById.TryGetValue(master, out var masterState)
						|| !DoublonAutoLogic.IsListingInScope(masterState.IsActive, scope)
						|| !string.IsNullOrEmpty(masterState.ParentId))
					{
						skippedCount += children.Count;
						continue;
					}

					List<string> eligibleChildren = new List<string>();
					foreach (string child in children)
					{
						if (alreadyLinkedInTx.Contains(child))
						{
							skippedCount++;
							continue;
						}
						if (!stateById.TryGetValue(child, out var childState)
							|| !DoublonAutoLogic.IsListingInScope(childState.IsActive, scope)
							|| !string.IsNullOrEmpty(childState.ParentId)
							|| childState.HasChildren)
						{
							skippedCount++;
							continue;
						}
						string pairKey = DoublonReviewLogic.CanonicalPairKey(master, child);
						if (string.IsNullOrEmpty(pairKey) || rejected.Contains(pairKey))
						{
							skippedCount++;
							continue;
						}
						eligibleChildren.Add(child);
					}

					// Refuse tout enfant en conflit rejeté avec un autre enfant du même groupe.
					List<string> safeChildren = new List<string>();
					foreach (string child in eligibleChildren)
					{
						bool conflict = false;
						foreach (string kept in safeChildren)
						{
							string k = DoublonReviewLogic.CanonicalPairKey(child, kept);
							if (!string.IsNullOrEmpty(k) && rejected.Contains(k))
							{
								conflict = true;
								break;
							}
						}
						if (conflict)
						{
							skippedCount++;
						}
						else
						{
							safeChildren.Add(child);
						}
					}

					if (safeChildren.Count == 0)
					{
						continue;
					}

					int groupLinked = 0;
					string batchReason = DoublonAutoLogic.FormatBatchReason(batchId, reasonCode, scope);
					pMaster.Value = master;
					pRevReason.Value = batchReason;

					foreach (string child in safeChildren)
					{
						pId.Value = child;
						int affected = await linkCmd.ExecuteNonQueryAsync();
						if (affected <= 0)
						{
							skippedCount++;
							continue;
						}
						alreadyLinkedInTx.Add(child);
						groupLinked++;
						linkedCount++;

						if (DoublonReviewLogic.TryCanonicalizePair(master, child, out string idA, out string idB))
						{
							pRevA.Value = idA;
							pRevB.Value = idB;
							await revCmd.ExecuteNonQueryAsync();
						}
					}

					if (groupLinked > 0)
					{
						groupsApplied++;
					}
				}

				await tx.CommitAsync();
			}
			catch
			{
				await tx.RollbackAsync();
				throw;
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return StatusCode(503, new
			{
				error = "Table property_doublon_review absente : exécuter infra/ovh/sql/20261123-property-doublon-review.sql sur MariaDB."
			});
		}

		List<object> recentBatches = await LoadRecentAutoBatchesAsync(conn);
		return Ok(new
		{
			batchId,
			scope,
			groupsApplied,
			linkedCount,
			skippedCount,
			recentBatches,
		});
	}

	/// <summary>
	/// Annule intégralement un lot d'auto-dédoublonnage précédemment appliqué :
	/// remet P_DoublonPropertyId à NULL sur les liens exacts du lot et supprime leur trace.
	/// </summary>
	[HttpPost("auto-undo")]
	public async Task<IActionResult> AutoUndo([FromBody] AutoUndoRequest request)
	{
		string batchId = request?.BatchId?.Trim();
		if (!DoublonAutoLogic.IsValidBatchId(batchId))
		{
			return BadRequest(new { error = "Identifiant de lot invalide." });
		}

		MySqlConnection conn = await OpenAsync();
		string likePattern = DoublonAutoLogic.BatchReasonPrefix + batchId + ":%";
		int unlinkedCount = 0;
		int removedReviews = 0;

		try
		{
			using MySqlTransaction tx = await conn.BeginTransactionAsync();
			try
			{
				List<(string A, string B)> pairs = new List<(string, string)>();
				using (MySqlCommand selCmd = conn.CreateCommand())
				{
					selCmd.Transaction = tx;
					selCmd.CommandText = @"
SELECT PDR_PropertyIdA, PDR_PropertyIdB
FROM property_doublon_review
WHERE PDR_Decision = 'confirmed'
  AND PDR_Reason LIKE @pattern";
					selCmd.Parameters.AddWithValue("@pattern", likePattern);
					using MySqlDataReader r = await selCmd.ExecuteReaderAsync();
					while (await r.ReadAsync())
					{
						string a = r.IsDBNull(0) ? null : r.GetString(0)?.Trim();
						string b = r.IsDBNull(1) ? null : r.GetString(1)?.Trim();
						if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b))
						{
							pairs.Add((a, b));
						}
					}
				}

				if (pairs.Count == 0)
				{
					await tx.RollbackAsync();
					return NotFound(new { error = "Lot introuvable ou déjà annulé." });
				}

				using (MySqlCommand unlinkCmd = conn.CreateCommand())
				{
					unlinkCmd.Transaction = tx;
					unlinkCmd.CommandText = DoublonReviewLogic.UnlinkRejectedPairSql;
					MySqlParameter pA = unlinkCmd.Parameters.Add("@idA", MySqlDbType.VarChar, 40);
					MySqlParameter pB = unlinkCmd.Parameters.Add("@idB", MySqlDbType.VarChar, 40);
					foreach ((string a, string b) in pairs)
					{
						pA.Value = a;
						pB.Value = b;
						unlinkedCount += await unlinkCmd.ExecuteNonQueryAsync();
					}
				}

				using (MySqlCommand delCmd = conn.CreateCommand())
				{
					delCmd.Transaction = tx;
					delCmd.CommandText = @"
DELETE FROM property_doublon_review
WHERE PDR_Decision = 'confirmed'
  AND PDR_Reason LIKE @pattern";
					delCmd.Parameters.AddWithValue("@pattern", likePattern);
					removedReviews = await delCmd.ExecuteNonQueryAsync();
				}

				await tx.CommitAsync();
			}
			catch
			{
				await tx.RollbackAsync();
				throw;
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return StatusCode(503, new
			{
				error = "Table property_doublon_review absente : exécuter infra/ovh/sql/20261123-property-doublon-review.sql sur MariaDB."
			});
		}

		List<object> recentBatches = await LoadRecentAutoBatchesAsync(conn);
		return Ok(new
		{
			batchId,
			unlinkedCount,
			removedReviewsCount = removedReviews,
			recentBatches,
		});
	}

	private static async Task<HashSet<string>> LoadRejectedKeysAsync(MySqlConnection conn, MySqlTransaction tx)
	{
		HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			using MySqlCommand cmd = conn.CreateCommand();
			cmd.Transaction = tx;
			cmd.CommandText = DoublonReviewLogic.SelectRejectedReviewsSql;
			using MySqlDataReader r = await cmd.ExecuteReaderAsync();
			while (await r.ReadAsync())
			{
				string a = r.IsDBNull(0) ? null : r.GetString(0);
				string b = r.IsDBNull(1) ? null : r.GetString(1);
				string key = DoublonReviewLogic.CanonicalPairKey(a, b);
				if (!string.IsNullOrEmpty(key))
				{
					keys.Add(key);
				}
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return keys;
		}
		return keys;
	}

	private static async Task<List<DoublonAutoLogic.Listing>> LoadAutoCandidatesAsync(
		MySqlConnection conn,
		string scope,
		string cp,
		string addressQuery,
		int? prix,
		int maxGroups)
	{
		bool isActive = scope == DoublonAutoLogic.ScopeActive;
		string stateClause = isActive
			? "P_State = 1 AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')"
			: "(P_State = 0 OR (P_DateFin IS NOT NULL AND P_DateFin >= '1000-01-01'))";

		StringBuilder innerWhere = new StringBuilder();
		innerWhere.Append(stateClause);
		innerWhere.Append(" AND IFNULL(P_EstRattrapage, 0) <> 4");
		innerWhere.Append(" AND P_CP IS NOT NULL AND TRIM(P_CP) <> ''");
		innerWhere.Append(" AND P_AdresseNum IS NOT NULL AND TRIM(P_AdresseNum) <> ''");
		innerWhere.Append(" AND P_AdresseRue IS NOT NULL AND TRIM(P_AdresseRue) <> ''");
		innerWhere.Append(" AND P_Prix > 0 AND P_Surface > 0");

		if (!string.IsNullOrEmpty(cp))
		{
			innerWhere.Append(" AND TRIM(P_CP) = @cp");
		}
		if (!string.IsNullOrEmpty(addressQuery))
		{
			innerWhere.Append(" AND CONCAT(TRIM(P_AdresseNum), ' ', TRIM(P_AdresseRue)) LIKE @addr");
		}
		if (prix.HasValue)
		{
			innerWhere.Append(" AND ROUND(P_Prix) = @prix");
		}

		// Sur les 360k+ biens expirés sans filtre, regrouper aussi par prix arrondi évite d'exploser le volume.
		bool splitExpiredByPrice = !isActive && string.IsNullOrEmpty(cp) && string.IsNullOrEmpty(addressQuery) && !prix.HasValue;
		string priceSelect = splitExpiredByPrice ? ", ROUND(P_Prix) AS prix_b" : "";
		string priceGroup = splitExpiredByPrice ? ", prix_b" : "";
		string priceJoin = splitExpiredByPrice ? " AND ROUND(p.P_Prix) = b.prix_b" : "";

		int bucketLimit = Math.Min(Math.Max(maxGroups * 4, 200), 1200);

		string sql = $@"
SELECT
  p.P_PropertyId,
  IFNULL(p.P_DoublonPropertyId, ''),
  p.P_State,
  IFNULL(p.P_CP, ''),
  IFNULL(p.P_AdresseNum, ''),
  IFNULL(p.P_AdresseRue, ''),
  IFNULL(p.P_TypeTransaction, ''),
  IFNULL(p.P_Type, ''),
  p.P_Prix,
  p.P_Surface,
  p.P_NbPieces,
  p.P_NbChambres,
  p.P_Etage,
  p.P_EstRecent,
  p.P_DateDebut,
  p.P_DateFin,
  p.P_DateCreation,
  IFNULL(p.P_Description, ''),
  IFNULL(p.P_Ads, ''),
  IFNULL(p.P_Annonceurs, '')
FROM property p
INNER JOIN (
  SELECT
    TRIM(P_CP) AS cp,
    LOWER(TRIM(P_AdresseNum)) AS num,
    LOWER(TRIM(P_AdresseRue)) AS rue,
    IFNULL(P_TypeTransaction, '') AS tx{priceSelect},
    COUNT(DISTINCT COALESCE(NULLIF(P_DoublonPropertyId, ''), P_PropertyId)) AS grp_cnt
  FROM property
  WHERE {innerWhere}
  GROUP BY cp, num, rue, tx{priceGroup}
  HAVING grp_cnt >= 2
  ORDER BY grp_cnt DESC
  LIMIT @bucketLimit
) b
  ON TRIM(p.P_CP) = b.cp
 AND LOWER(TRIM(p.P_AdresseNum)) = b.num
 AND LOWER(TRIM(p.P_AdresseRue)) = b.rue
 AND IFNULL(p.P_TypeTransaction, '') = b.tx{priceJoin}
WHERE {stateClause.Replace("P_", "p.P_")}
  AND IFNULL(p.P_EstRattrapage, 0) <> 4
  AND p.P_Prix > 0 AND p.P_Surface > 0";

		List<DoublonAutoLogic.Listing> rows = new List<DoublonAutoLogic.Listing>();
		using MySqlCommand cmd = conn.CreateCommand();
		cmd.CommandTimeout = 90;
		cmd.CommandText = sql;
		cmd.Parameters.AddWithValue("@bucketLimit", bucketLimit);
		if (!string.IsNullOrEmpty(cp))
		{
			cmd.Parameters.AddWithValue("@cp", cp);
		}
		if (!string.IsNullOrEmpty(addressQuery))
		{
			cmd.Parameters.AddWithValue("@addr", "%" + addressQuery + "%");
		}
		if (prix.HasValue)
		{
			cmd.Parameters.AddWithValue("@prix", prix.Value);
		}

		using MySqlDataReader r = await cmd.ExecuteReaderAsync();
		while (await r.ReadAsync())
		{
			string id = r.IsDBNull(0) ? null : r.GetString(0)?.Trim();
			if (string.IsNullOrEmpty(id))
			{
				continue;
			}
			int st = r.IsDBNull(2) ? 0 : Convert.ToInt32(r.GetValue(2), CultureInfo.InvariantCulture);
			DateTime? dateDebut = SafeReadDate(r, 14);
			DateTime? dateFin = SafeReadDate(r, 15);
			DateTime? dateCrea = SafeReadDate(r, 16);
			bool activeRow = DoublonAutoLogic.IsActiveState(st, dateFin);

			string rue = r.IsDBNull(5) ? "" : EncodingHelper.FixEncoding(r.GetString(5));
			string desc = r.IsDBNull(17) ? "" : EncodingHelper.FixEncoding(r.GetString(17));
			string ann = r.IsDBNull(19) ? "" : EncodingHelper.FixEncoding(r.GetString(19));

			rows.Add(new DoublonAutoLogic.Listing(
				PropertyId: id,
				ParentId: r.IsDBNull(1) ? "" : r.GetString(1)?.Trim() ?? "",
				IsActive: activeRow,
				Cp: r.IsDBNull(3) ? "" : r.GetString(3)?.Trim() ?? "",
				Num: r.IsDBNull(4) ? "" : r.GetString(4)?.Trim() ?? "",
				Rue: rue,
				Transaction: r.IsDBNull(6) ? "" : r.GetString(6)?.Trim() ?? "",
				Type: r.IsDBNull(7) ? "" : r.GetString(7)?.Trim() ?? "",
				Prix: r.IsDBNull(8) ? 0 : Convert.ToDouble(r.GetValue(8), CultureInfo.InvariantCulture),
				Surface: r.IsDBNull(9) ? 0 : Convert.ToDouble(r.GetValue(9), CultureInfo.InvariantCulture),
				NbPieces: r.IsDBNull(10) ? (int?)null : Convert.ToInt32(r.GetValue(10), CultureInfo.InvariantCulture),
				NbChambres: r.IsDBNull(11) ? (int?)null : Convert.ToInt32(r.GetValue(11), CultureInfo.InvariantCulture),
				Etage: r.IsDBNull(12) ? (int?)null : Convert.ToInt32(r.GetValue(12), CultureInfo.InvariantCulture),
				EstRecent: r.IsDBNull(13) ? (bool?)null : Convert.ToInt32(r.GetValue(13), CultureInfo.InvariantCulture) != 0,
				DateDebut: dateDebut,
				DateFin: dateFin,
				DateCreation: dateCrea,
				Description: desc,
				AdsJson: r.IsDBNull(18) ? "" : r.GetString(18) ?? "",
				AnnonceursJson: ann));
		}
		return rows;
	}

	private static async Task<Dictionary<string, (bool IsActive, string ParentId, bool HasChildren)>> LoadPropertyStatesAsync(
		MySqlConnection conn,
		MySqlTransaction tx,
		HashSet<string> ids)
	{
		Dictionary<string, (bool IsActive, string ParentId, bool HasChildren)> result =
			new Dictionary<string, (bool, string, bool)>(StringComparer.Ordinal);
		if (ids == null || ids.Count == 0)
		{
			return result;
		}
		List<string> list = ids.ToList();
		StringBuilder inClause = new StringBuilder();
		for (int i = 0; i < list.Count; i++)
		{
			if (i > 0)
			{
				inClause.Append(',');
			}
			inClause.Append("@id").Append(i);
		}

		using MySqlCommand cmd = conn.CreateCommand();
		cmd.Transaction = tx;
		cmd.CommandText = $@"
SELECT
  p.P_PropertyId,
  p.P_State,
  p.P_DateFin,
  IFNULL(p.P_DoublonPropertyId, ''),
  IFNULL(p.P_EstRattrapage, 0),
  EXISTS(SELECT 1 FROM property ch WHERE ch.P_DoublonPropertyId = p.P_PropertyId) AS has_children
FROM property p
WHERE p.P_PropertyId IN ({inClause})";
		for (int i = 0; i < list.Count; i++)
		{
			cmd.Parameters.AddWithValue("@id" + i, list[i]);
		}
		using MySqlDataReader r = await cmd.ExecuteReaderAsync();
		while (await r.ReadAsync())
		{
			string id = r.IsDBNull(0) ? null : r.GetString(0)?.Trim();
			if (string.IsNullOrEmpty(id))
			{
				continue;
			}
			int rattrap = r.IsDBNull(4) ? 0 : Convert.ToInt32(r.GetValue(4), CultureInfo.InvariantCulture);
			if (rattrap == 4)
			{
				continue;
			}
			int st = r.IsDBNull(1) ? 0 : Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture);
			DateTime? dateFin = SafeReadDate(r, 2);
			string parent = r.IsDBNull(3) ? "" : r.GetString(3)?.Trim() ?? "";
			bool hasChildren = !r.IsDBNull(5) && Convert.ToInt32(r.GetValue(5), CultureInfo.InvariantCulture) != 0;
			result[id] = (DoublonAutoLogic.IsActiveState(st, dateFin), parent, hasChildren);
		}
		return result;
	}

	private static async Task<List<object>> LoadRecentAutoBatchesAsync(MySqlConnection conn)
	{
		Dictionary<string, (string Scope, DateTime AppliedAt, string AppliedBy, int LinksCount, HashSet<string> Reasons)> byBatch =
			new Dictionary<string, (string, DateTime, string, int, HashSet<string>)>(StringComparer.Ordinal);
		try
		{
			using MySqlCommand cmd = conn.CreateCommand();
			cmd.CommandText = @"
SELECT PDR_Reason, IFNULL(PDR_ReviewedBy, 'admin'), MAX(PDR_ReviewedAt) AS applied_at, COUNT(*) AS links_count
FROM property_doublon_review
WHERE PDR_Decision = 'confirmed'
  AND PDR_Reason LIKE 'auto:%'
GROUP BY PDR_Reason, PDR_ReviewedBy
ORDER BY applied_at DESC
LIMIT 40";
			using MySqlDataReader r = await cmd.ExecuteReaderAsync();
			while (await r.ReadAsync())
			{
				string reason = r.IsDBNull(0) ? "" : r.GetString(0);
				if (!DoublonAutoLogic.TryParseBatchReason(reason, out string batchId, out string reasonCode, out string scope))
				{
					continue;
				}
				string by = r.IsDBNull(1) ? "admin" : r.GetString(1);
				DateTime at = r.IsDBNull(2) ? DateTime.MinValue : r.GetDateTime(2);
				int cnt = r.IsDBNull(3) ? 0 : Convert.ToInt32(r.GetValue(3), CultureInfo.InvariantCulture);

				if (byBatch.TryGetValue(batchId, out var cur))
				{
					DateTime latest = at > cur.AppliedAt ? at : cur.AppliedAt;
					cur.Reasons.Add(reasonCode);
					byBatch[batchId] = (cur.Scope, latest, cur.AppliedBy, cur.LinksCount + cnt, cur.Reasons);
				}
				else
				{
					byBatch[batchId] = (scope, at, by, cnt, new HashSet<string>(StringComparer.Ordinal) { reasonCode });
				}
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			return new List<object>();
		}

		return byBatch
			.OrderByDescending(kv => kv.Value.AppliedAt)
			.Take(10)
			.Select(kv => (object)new
			{
				batchId = kv.Key,
				scope = kv.Value.Scope,
				appliedAt = kv.Value.AppliedAt,
				appliedBy = kv.Value.AppliedBy,
				linksCount = kv.Value.LinksCount,
				reasons = kv.Value.Reasons.OrderBy(x => x, StringComparer.Ordinal).ToList(),
			})
			.ToList();
	}

	private static DateTime? SafeReadDate(MySqlDataReader reader, int ordinal)
	{
		if (reader.IsDBNull(ordinal))
		{
			return null;
		}
		try
		{
			DateTime dt = reader.GetDateTime(ordinal);
			return dt.Year >= 1000 ? dt : null;
		}
		catch
		{
			return null;
		}
	}

	private async Task<MySqlConnection> OpenAsync()
	{
		MySqlConnection conn = (MySqlConnection)_context.Database.GetDbConnection();
		if (conn.State != ConnectionState.Open)
		{
			await conn.OpenAsync();
		}
		return conn;
	}

	private async Task<object> BuildGroupPayloadAsync(DoublonCandidateStore.QueueSnapshot snap)
	{
		if (snap.Current == null)
		{
			return new
			{
				remainingCount = snap.Pending,
				confirmedCount = snap.Confirmed,
				rejectedCount = snap.Rejected,
				tableReady = snap.TableReady,
				currentIndex = 0,
				group = (object)null,
			};
		}

		List<string> ids = snap.Current.PropertyIds;
		List<Property> found = await _context.Property.AsNoTracking()
			.Where((Property p) => ids.Contains(p.PPropertyId))
			.ToListAsync();
		Dictionary<string, Property> byId = new Dictionary<string, Property>(StringComparer.Ordinal);
		foreach (Property property in found)
		{
			EncodingHelper.FixEncodingInStringProperties(property);
			byId[property.PPropertyId] = property;
		}
		List<Property> members = new List<Property>();
		foreach (string id in ids)
		{
			if (byId.TryGetValue(id, out Property property))
			{
				members.Add(property);
			}
		}

		return new
		{
			remainingCount = snap.Pending,
			confirmedCount = snap.Confirmed,
			rejectedCount = snap.Rejected,
			tableReady = snap.TableReady,
			currentIndex = snap.CurrentIndex,
			group = new
			{
				groupKey = snap.Current.GroupKey,
				pairCount = snap.Current.PairCount,
				memberCount = snap.Current.MemberCount,
				cp = snap.Current.Cp,
				prix = snap.Current.Prix,
				surfaceMin = snap.Current.SurfaceMin,
				surfaceMax = snap.Current.SurfaceMax,
				members,
			},
		};
	}

	private async Task<object> BuildNextPayloadAsync(int skip)
	{
		MySqlConnection conn = (MySqlConnection)_context.Database.GetDbConnection();
		if (conn.State != ConnectionState.Open)
		{
			await conn.OpenAsync();
		}

		HashSet<string> reviewedKeys = new HashSet<string>(StringComparer.Ordinal);
		int confirmedCount = 0;
		int rejectedCount = 0;
		bool tableReady = true;

		try
		{
			using MySqlCommand revCmd = conn.CreateCommand();
			revCmd.CommandText = DoublonReviewLogic.SelectAllReviewsSql;
			using MySqlDataReader r = await revCmd.ExecuteReaderAsync();
			while (await r.ReadAsync())
			{
				string a = r.IsDBNull(0) ? null : r.GetString(0)?.Trim();
				string b = r.IsDBNull(1) ? null : r.GetString(1)?.Trim();
				string dec = r.IsDBNull(2) ? null : r.GetString(2)?.Trim();
				string key = DoublonReviewLogic.CanonicalPairKey(a, b);
				if (!string.IsNullOrEmpty(key))
				{
					reviewedKeys.Add(key);
				}
				if (string.Equals(dec, DoublonReviewLogic.DecisionConfirmed, StringComparison.OrdinalIgnoreCase))
				{
					confirmedCount++;
				}
				else if (string.Equals(dec, DoublonReviewLogic.DecisionRejected, StringComparison.OrdinalIgnoreCase))
				{
					rejectedCount++;
				}
			}
		}
		catch (MySqlException ex) when (ex.Number == 1146)
		{
			tableReady = false;
		}

		List<DoublonReviewLogic.SuspiciousCandidate> candidates = new List<DoublonReviewLogic.SuspiciousCandidate>();
		using (MySqlCommand candCmd = conn.CreateCommand())
		{
			candCmd.CommandText = DoublonReviewLogic.SelectSuspiciousPairsBaseSql;
			candCmd.CommandTimeout = 60;
			using MySqlDataReader r = await candCmd.ExecuteReaderAsync();
			while (await r.ReadAsync())
			{
				candidates.Add(new DoublonReviewLogic.SuspiciousCandidate(
					DupId: r.IsDBNull(0) ? null : r.GetString(0),
					MasterId: r.IsDBNull(1) ? null : r.GetString(1),
					DupSurface: r.IsDBNull(2) ? (double?)null : Convert.ToDouble(r.GetValue(2)),
					MasterSurface: r.IsDBNull(3) ? (double?)null : Convert.ToDouble(r.GetValue(3)),
					DupPrix: r.IsDBNull(4) ? (double?)null : Convert.ToDouble(r.GetValue(4)),
					MasterPrix: r.IsDBNull(5) ? (double?)null : Convert.ToDouble(r.GetValue(5)),
					DupPieces: r.IsDBNull(6) ? (int?)null : Convert.ToInt32(r.GetValue(6)),
					MasterPieces: r.IsDBNull(7) ? (int?)null : Convert.ToInt32(r.GetValue(7)),
					DupCp: r.IsDBNull(8) ? null : r.GetString(8),
					MasterCp: r.IsDBNull(9) ? null : r.GetString(9),
					DupType: r.IsDBNull(10) ? null : r.GetString(10),
					MasterType: r.IsDBNull(11) ? null : r.GetString(11)));
			}
		}

		List<DoublonReviewLogic.ScoredPair> queue = DoublonReviewLogic.BuildReviewQueue(candidates, reviewedKeys);
		int remaining = queue.Count;
		if (remaining == 0)
		{
			return new
			{
				remainingCount = 0,
				confirmedCount,
				rejectedCount,
				tableReady,
				pair = (object)null,
			};
		}

		int idx = skip % remaining;
		DoublonReviewLogic.ScoredPair selected = queue[idx];

		Property left = await _context.Property.AsNoTracking().FirstOrDefaultAsync((Property p) => p.PPropertyId == selected.MasterId);
		Property right = await _context.Property.AsNoTracking().FirstOrDefaultAsync((Property p) => p.PPropertyId == selected.DupId);
		if (left != null)
		{
			EncodingHelper.FixEncodingInStringProperties(left);
		}
		if (right != null)
		{
			EncodingHelper.FixEncodingInStringProperties(right);
		}

		return new
		{
			remainingCount = remaining,
			confirmedCount,
			rejectedCount,
			tableReady,
			currentIndex = idx,
			pair = new
			{
				propertyIdA = selected.CanonicalIdA,
				propertyIdB = selected.CanonicalIdB,
				score = selected.Score,
				reasons = selected.Reasons,
				left,
				right,
			},
		};
	}
}
