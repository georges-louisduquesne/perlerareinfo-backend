using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApiPerleRare.Application.Doublons;

/// <summary>
/// Moteur pur de dédoublonnage automatique sécurisé (complémentaire à la file manuelle Admin).
/// Règles de sécurité invariantes :
/// - Séparation stricte entre biens actifs (<c>active</c>) et biens expirés (<c>expired</c>) : jamais de lien inter-états.
/// - Respect absolu des refus enregistrés dans <c>property_doublon_review</c> (y compris transitivement).
/// - Aucune réécriture d'un <c>P_DoublonPropertyId</c> déjà posé, ni création de chaîne à 2 niveaux.
/// - Critères gradués : URL/ID portail partagé, adresse exacte + texte très similaire, adresse + caractéristiques identiques hors neuf.
/// </summary>
internal static class DoublonAutoLogic
{
	internal const string ScopeActive = "active";

	internal const string ScopeExpired = "expired";

	internal const string RuleStrict = "strict";

	internal const string RuleAddressExact = "address_exact";

	internal const string RuleAll = "all";

	internal const string ReasonSharedAd = "shared-ad";

	internal const string ReasonAddressText = "address-text";

	internal const string ReasonAddressExact = "address-exact";

	internal const string ConfidenceCertitude = "certitude";

	internal const string ConfidenceElevee = "elevee";

	internal const string BatchReasonPrefix = "auto:";

	internal const double SurfaceWindowMeters = 1.0;

	internal const double StrictPriceToleranceRatio = 0.05;

	internal const int MinDescriptionChars = 80;

	internal const int MinShingles = 8;

	internal const double TextJaccardThreshold = 0.65;

	internal const double TextContainmentThreshold = 0.78;

	internal const int DefaultMaxGroups = 50;

	internal const int MaxGroupsLimit = 500;

	internal const int MaxLinksPerApply = 1000;

	private static readonly Regex BatchIdRegex = new Regex("^[a-zA-Z0-9-]{6,40}$", RegexOptions.Compiled);

	private static readonly string[] NewBuildKeywords =
	{
		"programme neuf",
		"vefa",
		"lots disponibles",
		"lot n ",
		"livraison 20",
		"du t1 au ",
		"du studio au ",
		"du 2 au 5 pieces",
		"residence neuve",
	};

	internal sealed record Listing(
		string PropertyId,
		string ParentId,
		bool IsActive,
		string Cp,
		string Num,
		string Rue,
		string Transaction,
		string Type,
		double Prix,
		double Surface,
		int? NbPieces,
		int? NbChambres,
		int? Etage,
		bool? EstRecent,
		DateTime? DateDebut,
		DateTime? DateFin,
		DateTime? DateCreation,
		string Description,
		string AdsJson,
		string AnnonceursJson);

	internal sealed record PairMatch(
		string ReasonCode,
		string ReasonLabel,
		string Confidence,
		int Priority);

	internal sealed record AutoGroupMember(
		string PropertyId,
		bool IsMaster,
		bool AlreadyLinked,
		string AgencyName,
		double Prix,
		double Surface,
		int? NbPieces,
		int? NbChambres,
		int? Etage,
		DateTime? DateDebut,
		DateTime? DateFin,
		string DescriptionPreview);

	internal sealed record AutoGroup(
		string GroupKey,
		string MasterId,
		IReadOnlyList<string> ToLinkIds,
		int AlreadyLinkedCount,
		string ReasonCode,
		string ReasonLabel,
		string Confidence,
		string Cp,
		string Adresse,
		int Prix,
		double SurfaceMin,
		double SurfaceMax,
		IReadOnlyList<AutoGroupMember> Members);

	internal sealed class AutoPlan
	{
		public string Scope { get; set; }

		public string Rule { get; set; }

		public int TotalCandidateGroups { get; set; }

		public int TotalLinksToCreate { get; set; }

		public int SharedAdCount { get; set; }

		public int AddressTextCount { get; set; }

		public int AddressExactCount { get; set; }

		public List<AutoGroup> Groups { get; } = new List<AutoGroup>();
	}

	internal static bool TryNormalizeScope(string raw, out string scope)
	{
		string s = (raw ?? ScopeActive).Trim().ToLowerInvariant();
		if (s == ScopeActive)
		{
			scope = ScopeActive;
			return true;
		}
		if (s == ScopeExpired)
		{
			scope = ScopeExpired;
			return true;
		}
		scope = null;
		return false;
	}

	internal static bool TryNormalizeRule(string raw, out string rule)
	{
		string r = (raw ?? RuleStrict).Trim().ToLowerInvariant();
		if (r == RuleStrict || r == RuleAddressExact || r == RuleAll)
		{
			rule = r;
			return true;
		}
		rule = null;
		return false;
	}

	internal static int ClampMaxGroups(int? requested)
	{
		if (!requested.HasValue || requested.Value <= 0)
		{
			return DefaultMaxGroups;
		}
		return Math.Min(requested.Value, MaxGroupsLimit);
	}

	internal static bool IsActiveState(int state, DateTime? dateFin)
	{
		return state == 1 && (!dateFin.HasValue || dateFin.Value.Year < 1000);
	}

	internal static bool IsListingInScope(bool isActive, string scope)
	{
		return scope == ScopeActive ? isActive : !isActive;
	}

	internal static bool IsValidBatchId(string batchId)
	{
		return !string.IsNullOrWhiteSpace(batchId) && BatchIdRegex.IsMatch(batchId.Trim());
	}

	internal static string CreateBatchId(DateTime parisNow)
	{
		string suffix = Guid.NewGuid().ToString("N").Substring(0, 6);
		return parisNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-" + suffix;
	}

	internal static string FormatBatchReason(string batchId, string reasonCode, string scope)
	{
		string cleanBatch = (batchId ?? "").Trim();
		string cleanReason = NormalizeReasonCode(reasonCode);
		string cleanScope = scope == ScopeExpired ? ScopeExpired : ScopeActive;
		string full = BatchReasonPrefix + cleanBatch + ":" + cleanReason + ":" + cleanScope;
		return full.Length > 120 ? full.Substring(0, 120) : full;
	}

	internal static bool TryParseBatchReason(string raw, out string batchId, out string reasonCode, out string scope)
	{
		batchId = null;
		reasonCode = null;
		scope = null;
		if (string.IsNullOrWhiteSpace(raw))
		{
			return false;
		}
		string trimmed = raw.Trim();
		if (!trimmed.StartsWith(BatchReasonPrefix, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string[] parts = trimmed.Split(':');
		if (parts.Length < 3 || !IsValidBatchId(parts[1]))
		{
			return false;
		}
		batchId = parts[1];
		reasonCode = parts[2];
		scope = parts.Length >= 4 ? parts[3] : ScopeActive;
		return true;
	}

	internal static string NormalizeReasonCode(string raw)
	{
		string r = (raw ?? "").Trim().ToLowerInvariant();
		if (r == ReasonSharedAd || r == ReasonAddressText || r == ReasonAddressExact)
		{
			return r;
		}
		return ReasonAddressExact;
	}

	internal static HashSet<string> ExtractAdKeys(string adsJson)
	{
		HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
		if (string.IsNullOrWhiteSpace(adsJson))
		{
			return keys;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(adsJson);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return keys;
			}
			foreach (JsonElement elem in doc.RootElement.EnumerateArray())
			{
				if (elem.ValueKind != JsonValueKind.Object)
				{
					continue;
				}
				if (elem.TryGetProperty("Id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.String)
				{
					string id = idEl.GetString()?.Trim().ToLowerInvariant();
					if (!string.IsNullOrEmpty(id) && id.Length >= 16)
					{
						keys.Add("id:" + id);
					}
				}
				if (elem.TryGetProperty("Url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String)
				{
					string normUrl = NormalizeAdUrl(urlEl.GetString());
					if (!string.IsNullOrEmpty(normUrl))
					{
						keys.Add("url:" + normUrl);
					}
				}
			}
		}
		catch
		{
			return keys;
		}
		return keys;
	}

	internal static string NormalizeAdUrl(string rawUrl)
	{
		if (string.IsNullOrWhiteSpace(rawUrl))
		{
			return "";
		}
		if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri uri))
		{
			return "";
		}
		if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
		{
			return "";
		}
		string host = (uri.Host ?? "").Trim().ToLowerInvariant();
		if (host.StartsWith("www.", StringComparison.Ordinal))
		{
			host = host.Substring(4);
		}
		string path = (uri.AbsolutePath ?? "").Trim().ToLowerInvariant().TrimEnd('/');
		if (string.IsNullOrEmpty(host) || path.Length < 8)
		{
			return "";
		}
		int digits = 0;
		foreach (char c in path)
		{
			if (char.IsDigit(c))
			{
				digits++;
			}
		}
		if (digits < 4)
		{
			return "";
		}
		return host + path;
	}

	internal static string NormalizeDescription(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return "";
		}
		string folded = raw.Replace("m²", "m2").Replace("M²", "m2").Normalize(NormalizationForm.FormD);
		StringBuilder sb = new StringBuilder(folded.Length);
		bool prevSpace = true;
		foreach (char c in folded)
		{
			UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
			if (cat == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			if (char.IsLetterOrDigit(c))
			{
				sb.Append(char.ToLowerInvariant(c));
				prevSpace = false;
			}
			else if (!prevSpace)
			{
				sb.Append(' ');
				prevSpace = true;
			}
		}
		return sb.ToString().Trim();
	}

	internal static HashSet<string> BuildWordShingles(string normalizedText)
	{
		HashSet<string> shingles = new HashSet<string>(StringComparer.Ordinal);
		if (string.IsNullOrEmpty(normalizedText) || normalizedText.Length < MinDescriptionChars)
		{
			return shingles;
		}
		string[] rawWords = normalizedText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		List<string> words = new List<string>(rawWords.Length);
		foreach (string w in rawWords)
		{
			if (w.Length >= 2)
			{
				words.Add(w);
			}
		}
		for (int i = 0; i + 2 < words.Count; i++)
		{
			shingles.Add(words[i] + " " + words[i + 1] + " " + words[i + 2]);
		}
		return shingles;
	}

	internal static (double Jaccard, double Containment) ComputeTextSimilarity(
		HashSet<string> shinglesA,
		HashSet<string> shinglesB)
	{
		if (shinglesA == null || shinglesB == null || shinglesA.Count < MinShingles || shinglesB.Count < MinShingles)
		{
			return (0, 0);
		}
		HashSet<string> smaller = shinglesA.Count <= shinglesB.Count ? shinglesA : shinglesB;
		HashSet<string> larger = ReferenceEquals(smaller, shinglesA) ? shinglesB : shinglesA;
		int inter = 0;
		foreach (string s in smaller)
		{
			if (larger.Contains(s))
			{
				inter++;
			}
		}
		if (inter == 0)
		{
			return (0, 0);
		}
		int union = shinglesA.Count + shinglesB.Count - inter;
		double jaccard = union > 0 ? (double)inter / union : 0;
		double containment = (double)inter / smaller.Count;
		return (jaccard, containment);
	}

	internal static bool LooksLikeNewBuild(bool? estRecent, string normalizedDescription)
	{
		if (estRecent == true)
		{
			return true;
		}
		if (string.IsNullOrEmpty(normalizedDescription))
		{
			return false;
		}
		foreach (string kw in NewBuildKeywords)
		{
			if (normalizedDescription.Contains(kw, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	internal static AutoPlan BuildAutoPlan(
		IEnumerable<Listing> listings,
		string scope,
		string rule,
		IReadOnlySet<string> rejectedPairKeys,
		int maxGroups = DefaultMaxGroups)
	{
		string normScope = TryNormalizeScope(scope, out string s) ? s : ScopeActive;
		string normRule = TryNormalizeRule(rule, out string r) ? r : RuleStrict;
		int limit = ClampMaxGroups(maxGroups);

		AutoPlan plan = new AutoPlan
		{
			Scope = normScope,
			Rule = normRule,
		};

		List<PreparedListing> eligible = new List<PreparedListing>();
		HashSet<string> seenIds = new HashSet<string>(StringComparer.Ordinal);
		HashSet<string> pointedIds = new HashSet<string>(StringComparer.Ordinal);

		foreach (Listing item in listings ?? Array.Empty<Listing>())
		{
			if (item == null || string.IsNullOrWhiteSpace(item.PropertyId))
			{
				continue;
			}
			string id = item.PropertyId.Trim();
			if (!seenIds.Add(id))
			{
				continue;
			}
			if (!IsListingInScope(item.IsActive, normScope))
			{
				continue;
			}
			string addrKey = DoublonRepublicationLogic.AddressKey(item.Cp, item.Num, item.Rue);
			if (string.IsNullOrEmpty(addrKey) || !(item.Prix > 0) || !(item.Surface > 0))
			{
				continue;
			}
			string parentId = item.ParentId?.Trim() ?? "";
			if (!string.IsNullOrEmpty(parentId) && !string.Equals(parentId, id, StringComparison.Ordinal))
			{
				pointedIds.Add(parentId);
			}
			string normDesc = NormalizeDescription(item.Description);
			eligible.Add(new PreparedListing(
				item,
				id,
				parentId,
				addrKey,
				(item.Transaction ?? "").Trim().ToUpperInvariant(),
				FoldSimple(item.Type),
				ExtractAdKeys(item.AdsJson),
				BuildWordShingles(normDesc),
				LooksLikeNewBuild(item.EstRecent, normDesc),
				FirstAgencyName(item.AnnonceursJson)));
		}

		Dictionary<string, List<PreparedListing>> buckets = new Dictionary<string, List<PreparedListing>>(StringComparer.Ordinal);
		foreach (PreparedListing item in eligible)
		{
			string bucketKey = item.AddressKey + "|" + item.Transaction;
			if (!buckets.TryGetValue(bucketKey, out List<PreparedListing> list))
			{
				list = new List<PreparedListing>();
				buckets[bucketKey] = list;
			}
			list.Add(item);
		}

		bool IsRejected(string idA, string idB)
		{
			if (rejectedPairKeys == null || rejectedPairKeys.Count == 0)
			{
				return false;
			}
			string key = DoublonReviewLogic.CanonicalPairKey(idA, idB);
			return !string.IsNullOrEmpty(key) && rejectedPairKeys.Contains(key);
		}

		List<(int Priority, AutoGroup Group)> allGroups = new List<(int, AutoGroup)>();

		foreach (List<PreparedListing> bucket in buckets.Values)
		{
			if (bucket.Count < 2)
			{
				continue;
			}

			int n = bucket.Count;
			List<(int A, int B, PairMatch Match)> edges = new List<(int, int, PairMatch)>();
			for (int i = 0; i < n; i++)
			{
				for (int j = i + 1; j < n; j++)
				{
					PairMatch match = EvaluatePair(bucket[i], bucket[j], normRule, IsRejected);
					if (match != null)
					{
						edges.Add((i, j, match));
					}
				}
			}

			if (edges.Count == 0)
			{
				continue;
			}

			// Relie d'abord par arêtes les plus fiables (shared-ad > address-text > address-exact),
			// sans jamais fusionner deux composantes qui contiennent une paire refusée.
			edges.Sort((x, y) =>
			{
				int cmp = y.Match.Priority.CompareTo(x.Match.Priority);
				if (cmp != 0)
				{
					return cmp;
				}
				cmp = string.CompareOrdinal(bucket[x.A].Id, bucket[y.A].Id);
				return cmp != 0 ? cmp : string.CompareOrdinal(bucket[x.B].Id, bucket[y.B].Id);
			});

			int[] compOf = new int[n];
			List<List<int>> components = new List<List<int>>(n);
			Dictionary<string, int> indexById = new Dictionary<string, int>(StringComparer.Ordinal);
			for (int i = 0; i < n; i++)
			{
				compOf[i] = i;
				components.Add(new List<int> { i });
				indexById[bucket[i].Id] = i;
			}

			void TryMergeComponents(int a, int b)
			{
				int ca = compOf[a];
				int cb = compOf[b];
				if (ca == cb)
				{
					return;
				}
				foreach (int ma in components[ca])
				{
					foreach (int mb in components[cb])
					{
						if (IsRejected(bucket[ma].Id, bucket[mb].Id))
						{
							return;
						}
					}
				}
				foreach (int mb in components[cb])
				{
					compOf[mb] = ca;
					components[ca].Add(mb);
				}
				components[cb].Clear();
			}

			// Préserve les liens existants (enfant -> maître) dans le même bucket afin que
			// tout nouvel orphelin qui matche un enfant rejoigne directement le maître du groupe.
			for (int i = 0; i < n; i++)
			{
				string parent = bucket[i].ParentId;
				if (!string.IsNullOrEmpty(parent) && indexById.TryGetValue(parent, out int pIdx))
				{
					TryMergeComponents(pIdx, i);
				}
			}

			foreach ((int a, int b, PairMatch _) in edges)
			{
				TryMergeComponents(a, b);
			}

			foreach (List<int> indices in components)
			{
				if (indices.Count < 2)
				{
					continue;
				}

				HashSet<string> compIds = new HashSet<string>(indices.Select(idx => bucket[idx].Id), StringComparer.Ordinal);
				List<PreparedListing> members = indices.Select(idx => bucket[idx]).ToList();

				PreparedListing master = ChooseClusterMaster(members, compIds, pointedIds);
				if (master == null)
				{
					continue;
				}

				// Ne rattache que des fiches libres (P_DoublonPropertyId vide) qui ne sont pas elles-mêmes maîtres d'enfants existants.
				List<PreparedListing> toLink = members
					.Where(m => !string.Equals(m.Id, master.Id, StringComparison.Ordinal)
						&& string.IsNullOrEmpty(m.ParentId)
						&& !pointedIds.Contains(m.Id))
					.OrderBy(m => m.Id, StringComparer.Ordinal)
					.ToList();

				if (toLink.Count == 0)
				{
					continue;
				}

				HashSet<string> toLinkSet = new HashSet<string>(toLink.Select(m => m.Id), StringComparer.Ordinal);
				int alreadyLinkedCount = members.Count(m =>
					!string.Equals(m.Id, master.Id, StringComparison.Ordinal)
					&& string.Equals(m.ParentId, master.Id, StringComparison.Ordinal));

				PairMatch bestMatch = null;
				foreach ((int a, int b, PairMatch match) in edges)
				{
					string idA = bucket[a].Id;
					string idB = bucket[b].Id;
					if (!compIds.Contains(idA) || !compIds.Contains(idB))
					{
						continue;
					}
					if (!toLinkSet.Contains(idA) && !toLinkSet.Contains(idB))
					{
						continue;
					}
					if (bestMatch == null || match.Priority > bestMatch.Priority)
					{
						bestMatch = match;
					}
				}
				if (bestMatch == null)
				{
					continue;
				}

				List<AutoGroupMember> viewMembers = new List<AutoGroupMember>();
				viewMembers.Add(ToViewMember(master, isMaster: true, alreadyLinked: false));
				foreach (PreparedListing m in toLink)
				{
					viewMembers.Add(ToViewMember(m, isMaster: false, alreadyLinked: false));
				}
				foreach (PreparedListing m in members
					.Where(m => !string.Equals(m.Id, master.Id, StringComparison.Ordinal) && !toLinkSet.Contains(m.Id))
					.OrderBy(m => m.Id, StringComparer.Ordinal))
				{
					viewMembers.Add(ToViewMember(m, isMaster: false, alreadyLinked: true));
				}

				string adresse = ((master.Raw.Num ?? "").Trim() + " " + (master.Raw.Rue ?? "").Trim()).Trim();
				List<string> keyIds = new List<string> { master.Id };
				keyIds.AddRange(toLink.Select(m => m.Id));

				AutoGroup group = new AutoGroup(
					GroupKey: DoublonCandidateLogic.GroupKeyFor(keyIds),
					MasterId: master.Id,
					ToLinkIds: toLink.Select(m => m.Id).ToList(),
					AlreadyLinkedCount: alreadyLinkedCount,
					ReasonCode: bestMatch.ReasonCode,
					ReasonLabel: bestMatch.ReasonLabel,
					Confidence: bestMatch.Confidence,
					Cp: (master.Raw.Cp ?? "").Trim(),
					Adresse: adresse,
					Prix: (int)Math.Round(master.Raw.Prix),
					SurfaceMin: members.Min(m => m.Raw.Surface),
					SurfaceMax: members.Max(m => m.Raw.Surface),
					Members: viewMembers);

				allGroups.Add((bestMatch.Priority, group));
			}
		}

		allGroups.Sort((x, y) =>
		{
			int cmp = y.Priority.CompareTo(x.Priority);
			if (cmp != 0)
			{
				return cmp;
			}
			cmp = y.Group.ToLinkIds.Count.CompareTo(x.Group.ToLinkIds.Count);
			if (cmp != 0)
			{
				return cmp;
			}
			cmp = string.CompareOrdinal(x.Group.Cp, y.Group.Cp);
			if (cmp != 0)
			{
				return cmp;
			}
			cmp = x.Group.Prix.CompareTo(y.Group.Prix);
			return cmp != 0 ? cmp : string.CompareOrdinal(x.Group.MasterId, y.Group.MasterId);
		});

		plan.TotalCandidateGroups = allGroups.Count;
		foreach ((int _, AutoGroup group) in allGroups)
		{
			plan.TotalLinksToCreate += group.ToLinkIds.Count;
			if (group.ReasonCode == ReasonSharedAd)
			{
				plan.SharedAdCount++;
			}
			else if (group.ReasonCode == ReasonAddressText)
			{
				plan.AddressTextCount++;
			}
			else if (group.ReasonCode == ReasonAddressExact)
			{
				plan.AddressExactCount++;
			}
		}

		for (int i = 0; i < allGroups.Count && i < limit; i++)
		{
			plan.Groups.Add(allGroups[i].Group);
		}

		return plan;
	}

	private static PairMatch EvaluatePair(
		PreparedListing a,
		PreparedListing b,
		string rule,
		Func<string, string, bool> isRejected)
	{
		if (isRejected(a.Id, b.Id))
		{
			return null;
		}
		if (!string.IsNullOrEmpty(a.TypeFolded) && !string.IsNullOrEmpty(b.TypeFolded)
			&& !string.Equals(a.TypeFolded, b.TypeFolded, StringComparison.Ordinal))
		{
			return null;
		}
		if (Math.Abs(a.Raw.Surface - b.Raw.Surface) > SurfaceWindowMeters + 0.001)
		{
			return null;
		}
		if (a.Raw.NbPieces.HasValue && b.Raw.NbPieces.HasValue
			&& a.Raw.NbPieces.Value > 0 && b.Raw.NbPieces.Value > 0
			&& a.Raw.NbPieces.Value != b.Raw.NbPieces.Value)
		{
			return null;
		}
		if (a.Raw.Etage.HasValue && b.Raw.Etage.HasValue
			&& a.Raw.Etage.Value > 0 && b.Raw.Etage.Value > 0
			&& a.Raw.Etage.Value != b.Raw.Etage.Value)
		{
			return null;
		}

		double maxPrice = Math.Max(a.Raw.Prix, b.Raw.Prix);
		double priceDiffRatio = maxPrice > 0 ? Math.Abs(a.Raw.Prix - b.Raw.Prix) / maxPrice : 1.0;

		bool allowStrict = rule == RuleStrict || rule == RuleAll;
		bool allowAddressExact = rule == RuleAddressExact || rule == RuleAll;

		if (allowStrict && priceDiffRatio <= StrictPriceToleranceRatio + 0.0001)
		{
			int sharedAds = CountSharedKeys(a.AdKeys, b.AdKeys);
			if (sharedAds > 0)
			{
				string label = sharedAds > 1
					? $"Annonce portail identique ({sharedAds} liens communs)"
					: "Annonce portail identique";
				return new PairMatch(ReasonSharedAd, label, ConfidenceCertitude, 3);
			}

			(double jaccard, double containment) = ComputeTextSimilarity(a.Shingles, b.Shingles);
			if (jaccard >= TextJaccardThreshold || containment >= TextContainmentThreshold)
			{
				int pct = (int)Math.Round(Math.Max(jaccard, containment) * 100.0);
				return new PairMatch(ReasonAddressText, $"Même adresse + texte similaire ({pct} %)", ConfidenceCertitude, 2);
			}
		}

		if (allowAddressExact && Math.Round(a.Raw.Prix) == Math.Round(b.Raw.Prix))
		{
			if (a.Raw.NbChambres.HasValue && b.Raw.NbChambres.HasValue
				&& a.Raw.NbChambres.Value > 0 && b.Raw.NbChambres.Value > 0
				&& a.Raw.NbChambres.Value != b.Raw.NbChambres.Value)
			{
				return null;
			}
			if (a.IsNewBuild || b.IsNewBuild)
			{
				return null;
			}
			return new PairMatch(
				ReasonAddressExact,
				"Même adresse, prix, surface (±1 m²), pièces et étage",
				ConfidenceElevee,
				1);
		}

		return null;
	}

	private static PreparedListing ChooseClusterMaster(
		List<PreparedListing> members,
		HashSet<string> compIds,
		HashSet<string> pointedIds)
	{
		// 1. Préfère un maître déjà constitué (parent vide et au moins un enfant existant dans la base ou dans le cluster).
		List<PreparedListing> existingMasters = members
			.Where(m => string.IsNullOrEmpty(m.ParentId)
				&& (pointedIds.Contains(m.Id) || members.Any(other => string.Equals(other.ParentId, m.Id, StringComparison.Ordinal))))
			.ToList();
		if (existingMasters.Count > 0)
		{
			existingMasters.Sort(CompareMasterPriority);
			return existingMasters[0];
		}

		// 2. Sinon, si tous les membres déjà liés pointent vers un parent présent dans le cluster, le choisir.
		List<PreparedListing> roots = members
			.Where(m => string.IsNullOrEmpty(m.ParentId))
			.ToList();
		if (roots.Count > 0)
		{
			roots.Sort(CompareMasterPriority);
			return roots[0];
		}

		// 3. Tous les membres ont déjà un parent : rien à rattacher.
		return null;
	}

	private static int CompareMasterPriority(PreparedListing a, PreparedListing b)
	{
		int cmp = CompareNullableValidDate(a.Raw.DateDebut, b.Raw.DateDebut);
		if (cmp != 0)
		{
			return cmp;
		}
		cmp = CompareNullableValidDate(a.Raw.DateCreation, b.Raw.DateCreation);
		if (cmp != 0)
		{
			return cmp;
		}
		return string.CompareOrdinal(a.Id, b.Id);
	}

	private static int CompareNullableValidDate(DateTime? a, DateTime? b)
	{
		bool aValid = a.HasValue && a.Value.Year >= 1000;
		bool bValid = b.HasValue && b.Value.Year >= 1000;
		if (aValid && bValid)
		{
			return DateTime.Compare(a.Value, b.Value);
		}
		if (aValid)
		{
			return -1;
		}
		if (bValid)
		{
			return 1;
		}
		return 0;
	}

	private static AutoGroupMember ToViewMember(PreparedListing item, bool isMaster, bool alreadyLinked)
	{
		string desc = (item.Raw.Description ?? "").Trim();
		if (desc.Length > 180)
		{
			desc = desc.Substring(0, 180) + "…";
		}
		return new AutoGroupMember(
			PropertyId: item.Id,
			IsMaster: isMaster,
			AlreadyLinked: alreadyLinked,
			AgencyName: item.AgencyName,
			Prix: item.Raw.Prix,
			Surface: item.Raw.Surface,
			NbPieces: item.Raw.NbPieces,
			NbChambres: item.Raw.NbChambres,
			Etage: item.Raw.Etage,
			DateDebut: item.Raw.DateDebut,
			DateFin: item.Raw.DateFin,
			DescriptionPreview: desc);
	}

	private static int CountSharedKeys(HashSet<string> left, HashSet<string> right)
	{
		if (left == null || right == null || left.Count == 0 || right.Count == 0)
		{
			return 0;
		}
		HashSet<string> smaller = left.Count <= right.Count ? left : right;
		HashSet<string> larger = ReferenceEquals(smaller, left) ? right : left;
		int count = 0;
		foreach (string key in smaller)
		{
			if (larger.Contains(key))
			{
				count++;
			}
		}
		return count;
	}

	private static string FoldSimple(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return "";
		}
		string form = raw.Trim().Normalize(NormalizationForm.FormD);
		StringBuilder sb = new StringBuilder(form.Length);
		foreach (char c in form)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			if (char.IsLetterOrDigit(c))
			{
				sb.Append(char.ToLowerInvariant(c));
			}
		}
		return sb.ToString();
	}

	private static string FirstAgencyName(string annonceursJson)
	{
		if (string.IsNullOrWhiteSpace(annonceursJson))
		{
			return "Agence non renseignée";
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(annonceursJson);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return "Agence non renseignée";
			}
			foreach (JsonElement elem in doc.RootElement.EnumerateArray())
			{
				if (elem.ValueKind == JsonValueKind.Object
					&& elem.TryGetProperty("Name", out JsonElement nameEl)
					&& nameEl.ValueKind == JsonValueKind.String)
				{
					string name = nameEl.GetString()?.Trim();
					if (!string.IsNullOrEmpty(name))
					{
						return name;
					}
				}
			}
		}
		catch
		{
			return "Agence non renseignée";
		}
		return "Agence non renseignée";
	}

	private sealed record PreparedListing(
		Listing Raw,
		string Id,
		string ParentId,
		string AddressKey,
		string Transaction,
		string TypeFolded,
		HashSet<string> AdKeys,
		HashSet<string> Shingles,
		bool IsNewBuild,
		string AgencyName);
}
