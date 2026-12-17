using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace ApiPerleRare.Application.Reseaux;

internal enum ReseauxResetDecision
{
	None,
	RecordOnly,
	Reset,
}

internal sealed class ReseauPost
{
	public string Id { get; init; }

	public string Reseau { get; init; }

	public string Url { get; init; }

	public DateTime PublishedUtc { get; init; }

	public string Vignette { get; init; }

	public string Texte { get; init; }

	public int Likes { get; set; }

	public int Commentaires { get; init; }

	public string Likeurs { get; set; }

	/// <summary>Lignes like/commentaire : compte et heure de Paris, éventuellement vide.</summary>
	public string Reactions { get; set; }

	/// <summary>Le scrape a fourni la liste des commentaires (même vide).</summary>
	public bool CommentsKnown { get; set; }

	/// <summary>Le scrape a fourni les personnes qui ont réagi, même si la liste est vide.</summary>
	public bool LikersKnown { get; set; }

	/// <summary>Identifiants de profil vus sur les likes de ce passage.</summary>
	public List<string> LikerAccounts { get; set; }
}

internal sealed class ReseauConstat
{
	public string Type { get; init; }

	public string Compte { get; init; }

	public string Date { get; init; }
}

internal sealed class ReseauReactions
{
	public IReadOnlyList<ReseauConstat> Likes { get; init; } = Array.Empty<ReseauConstat>();

	public IReadOnlyList<ReseauConstat> Commentaires { get; init; } = Array.Empty<ReseauConstat>();
}

internal sealed class ReseauSollicitationPick
{
	public uint Id { get; init; }

	public DateTime DateEnvoi { get; init; }
}

internal sealed class ReseauEnvoiJour
{
	public uint Ref { get; init; }

	public DateTime DateEnvoi { get; init; }
}

internal sealed class ReseauxConseillerPick
{
	public uint Ref { get; init; }

	public string Prenom { get; init; }

	public string Nom { get; init; }

	public int Solde { get; init; }
}

/// <summary>
/// Règles de la page Réseaux sociaux : modèles, éligibilité, quota du lundi, posts.
/// </summary>
internal static class ReseauxSociauxLogic
{
	internal const string Like = "like";

	internal const string Commentaire = "commentaire";

	internal const string LinkedIn = "linkedin";

	internal const string Instagram = "instagram";

	internal const string WeekParam = "RESEAUX_QUOTA_WEEK";

	internal const string SyncParam = "RESEAUX_POSTS_SYNC";

	internal const int PostsPerNetwork = 6;

	/// <summary>Plafond de comptes likés relus par publication. Au-delà, la liste peut être plus courte que le compteur.</summary>
	internal const int MaxLikersPerPost = 100;

	internal const int PostsShown = 6;

	internal const int SollicitationsShown = 50;

	/// <summary>Jours civils couverts par l'histogramme, aujourd'hui inclus.</summary>
	internal const int SollicitationsFenetreJours = 60;

	/// <summary>J, J-1 … J-6 : sept jours civils, heure de Paris.</summary>
	internal const int JoursVolume = 7;

	internal const int SyncStaleSeconds = 2 * 60 * 60;

	internal const int QuotaMax = 100;

	/// <summary>Conseiller actif hors statut Candidat. Même règle que <see cref="IsConseillerReseaux"/>.</summary>
	internal const string ConseillerActifPredicate = "CP_Actif = 1 AND LOWER(TRIM(IFNULL(CP_Statut, ''))) <> 'candidat'";

	internal static string DefaultLikeContenu()
	{
		return "Bonjour {prenom},\n\nPourrais-tu aimer cette publication Perle Rare ?\n{url}\n\nMerci !";
	}

	internal static string DefaultCommentaireContenu()
	{
		return "Bonjour {prenom},\n\nPourrais-tu copier-coller un message en commentaire de cette publication ?\n{url}\n\nMerci !";
	}

	internal static bool IsType(string type)
	{
		return type == Like || type == Commentaire;
	}

	internal static bool IsReseau(string reseau)
	{
		return reseau == LinkedIn || reseau == Instagram;
	}

	/// <summary>Le conseiller admin a la référence 0. Seule une référence négative est invalide.</summary>
	internal static bool IsConseillerId(int id)
	{
		return id >= 0;
	}

	/// <summary>Un candidat, même CP_Actif = 1, n'est pas un conseiller à solliciter.</summary>
	internal static bool IsConseillerReseaux(int? actif, string statut)
	{
		if (actif != 1)
		{
			return false;
		}
		return !string.Equals((statut ?? string.Empty).Trim(), "Candidat", StringComparison.OrdinalIgnoreCase);
	}

	internal static string ApplyTemplate(string contenu, string prenom, string nom, string url)
	{
		return (contenu ?? string.Empty)
			.Replace("{prenom}", prenom ?? string.Empty, StringComparison.Ordinal)
			.Replace("{nom}", nom ?? string.Empty, StringComparison.Ordinal)
			.Replace("{url}", url ?? string.Empty, StringComparison.Ordinal);
	}

	internal static int ClampQuota(int value)
	{
		if (value < 0)
		{
			return 0;
		}
		return value > QuotaMax ? QuotaMax : value;
	}

	/// <summary>
	/// Première saisie : un quota posé alors que le solde est encore à 0 remplit le solde pour la semaine en cours.
	/// Ensuite le solde ne dépasse pas le quota.
	/// </summary>
	internal static (int Quota, int Solde) ApplyQuotaEdit(int previousQuota, int previousSolde, int requestedQuota, int requestedSolde)
	{
		int quota = ClampQuota(requestedQuota);
		int solde = ClampQuota(requestedSolde);
		if (previousQuota == 0 && previousSolde == 0 && quota > 0 && solde == 0)
		{
			solde = quota;
		}
		if (solde > quota)
		{
			solde = quota;
		}
		return (quota, solde);
	}

	/// <summary>Somme des soldes encore envoyables. Un solde nul ou négatif compte pour 0.</summary>
	internal static int SoldeRestant(IEnumerable<int> soldes)
	{
		if (soldes == null)
		{
			return 0;
		}
		int sum = 0;
		foreach (int solde in soldes)
		{
			if (solde > 0)
			{
				sum += solde;
			}
		}
		return sum;
	}

	internal static bool CanSolicit(int solde, bool alreadySolicited)
	{
		return solde > 0 && !alreadySolicited;
	}

	internal static IReadOnlyList<ReseauxConseillerPick> Eligible(
		IEnumerable<ReseauxConseillerPick> conseillers,
		string postId,
		string reseau,
		IEnumerable<(string PostId, string Reseau, uint Ref)> pairs)
	{
		var taken = new HashSet<uint>();
		if (pairs != null)
		{
			foreach ((string pairPost, string pairReseau, uint pairRef) in pairs)
			{
				if (pairPost == postId && pairReseau == reseau)
				{
					taken.Add(pairRef);
				}
			}
		}
		return (conseillers ?? Array.Empty<ReseauxConseillerPick>())
			.Where((ReseauxConseillerPick c) => c != null && CanSolicit(c.Solde, taken.Contains(c.Ref)))
			.OrderByDescending((ReseauxConseillerPick c) => c.Solde)
			.ThenBy((ReseauxConseillerPick c) => c.Prenom ?? string.Empty, StringComparer.Create(new CultureInfo("fr-FR"), ignoreCase: true))
			.ThenBy((ReseauxConseillerPick c) => c.Nom ?? string.Empty, StringComparer.Create(new CultureInfo("fr-FR"), ignoreCase: true))
			.ToList();
	}

	internal static ReseauxResetDecision DecideReset(int storedWeekKey, int currentWeekKey)
	{
		if (currentWeekKey <= 0)
		{
			return ReseauxResetDecision.None;
		}
		if (storedWeekKey <= 0)
		{
			return ReseauxResetDecision.RecordOnly;
		}
		return storedWeekKey == currentWeekKey ? ReseauxResetDecision.None : ReseauxResetDecision.Reset;
	}

	/// <summary>
	/// Volume de sollicitations par conseiller. L'index 0 est le jour civil de <paramref name="aujourdhuiParis"/>,
	/// l'index 6 est six jours plus tôt. Les dates d'envoi sont déjà en heure de Paris.
	/// </summary>
	internal static Dictionary<uint, int[]> VolumesParJour(IEnumerable<ReseauEnvoiJour> envois, DateTime aujourdhuiParis)
	{
		var volumes = new Dictionary<uint, int[]>();
		if (envois == null)
		{
			return volumes;
		}
		DateTime jour = aujourdhuiParis.Date;
		foreach (ReseauEnvoiJour envoi in envois)
		{
			if (envoi == null)
			{
				continue;
			}
			int offset = (jour - envoi.DateEnvoi.Date).Days;
			if (offset < 0 || offset >= JoursVolume)
			{
				continue;
			}
			if (!volumes.TryGetValue(envoi.Ref, out int[] counts))
			{
				counts = new int[JoursVolume];
				volumes[envoi.Ref] = counts;
			}
			counts[offset]++;
		}
		return volumes;
	}

	internal static int[] JoursDe(IReadOnlyDictionary<uint, int[]> volumes, uint refConseiller)
	{
		if (volumes != null && volumes.TryGetValue(refConseiller, out int[] jours) && jours != null && jours.Length == JoursVolume)
		{
			return jours;
		}
		return new int[JoursVolume];
	}

	/// <summary>Clé année ISO × 100 + numéro de semaine. Le lundi 00:00 heure de Paris ouvre une nouvelle clé.</summary>
	internal static int IsoWeekKey(DateTime parisLocal)
	{
		DateTime date = parisLocal.Date;
		return ISOWeek.GetYear(date) * 100 + ISOWeek.GetWeekOfYear(date);
	}

	internal static TimeZoneInfo ParisTimeZone()
	{
		if (TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Paris", out TimeZoneInfo paris))
		{
			return paris;
		}
		return TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
	}

	internal static DateTime ToParisUnspecified(DateTime instant, TimeZoneInfo paris)
	{
		DateTime utc = instant.Kind == DateTimeKind.Utc
			? instant
			: DateTime.SpecifyKind(instant, DateTimeKind.Utc);
		DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, paris);
		return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
	}

	internal static string FormatParis(DateTime parisLocal)
	{
		return parisLocal.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
	}

	private static string FormatIsoParis(DateTime parisLocal)
	{
		return parisLocal.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
	}

	internal static bool SyncIsStale(int storedUnix, int nowUnix)
	{
		if (storedUnix <= 0 || nowUnix <= 0)
		{
			return true;
		}
		return nowUnix - storedUnix >= SyncStaleSeconds;
	}

	/// <summary>
	/// Le cache n'est à jour que si LinkedIn et Instagram ont répondu.
	/// Un réseau manquant laisse l'horloge ancienne : la page suivante relance le chargement.
	/// </summary>
	internal static bool SyncCoversBothNetworks(bool linkedInReceived, bool instagramReceived)
	{
		return linkedInReceived && instagramReceived;
	}

	/// <summary>Minuit du premier jour de la fenêtre (aujourd'hui et les 59 jours d'avant).</summary>
	internal static DateTime FenetreDepuis(DateTime paris)
	{
		return paris.Date.AddDays(1 - SollicitationsFenetreJours);
	}

	/// <summary>Les dernières sollicitations, du plus récent envoi au plus ancien.</summary>
	internal static IReadOnlyList<ReseauSollicitationPick> LatestSollicitations(IEnumerable<ReseauSollicitationPick> rows, int limit)
	{
		int take = limit <= 0 ? SollicitationsShown : limit;
		return (rows ?? Array.Empty<ReseauSollicitationPick>())
			.Where((ReseauSollicitationPick row) => row != null)
			.OrderByDescending((ReseauSollicitationPick row) => row.DateEnvoi)
			.ThenByDescending((ReseauSollicitationPick row) => row.Id)
			.Take(take)
			.ToList();
	}

	internal static IReadOnlyList<ReseauPost> Latest(IEnumerable<ReseauPost> posts, int limit)
	{
		int take = limit <= 0 ? PostsShown : limit;
		return (posts ?? Array.Empty<ReseauPost>())
			.Where((ReseauPost p) => p != null && !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.Url))
			.OrderByDescending((ReseauPost p) => p.PublishedUtc)
			.ThenBy((ReseauPost p) => p.Reseau, StringComparer.Ordinal)
			.ThenBy((ReseauPost p) => p.Id, StringComparer.Ordinal)
			.Take(take)
			.ToList();
	}

	internal static IReadOnlyList<ReseauPost> ParseLinkedIn(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return Array.Empty<ReseauPost>();
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return Array.Empty<ReseauPost>();
			}
			var posts = new List<ReseauPost>();
			var slugs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
			var names = new Dictionary<string, List<string>>(StringComparer.Ordinal);
			var comments = new Dictionary<string, List<ReseauConstat>>(StringComparer.Ordinal);
			var knownLikers = new HashSet<string>(StringComparer.Ordinal);
			foreach (JsonElement item in doc.RootElement.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object)
				{
					continue;
				}
				string type = ReadString(item, "type");
				if (type == "reaction")
				{
					AddLinkedInPerson(item, slugs, names);
					continue;
				}
				if (type == "comment")
				{
					AddLinkedInComment(item, comments);
					continue;
				}
				ReseauPost post = ReadLinkedIn(item, LinkedIn);
				if (post == null)
				{
					continue;
				}
				posts.Add(post);
				if (item.TryGetProperty("reactionIds", out JsonElement ids) && ids.ValueKind == JsonValueKind.Array)
				{
					knownLikers.Add(post.Id);
				}
				if (item.TryGetProperty("comments", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
				{
					post.CommentsKnown = true;
					foreach (JsonElement entry in list.EnumerateArray())
					{
						ReseauConstat row = ReadLinkedInComment(entry);
						if (row != null)
						{
							AddComment(comments, post.Id, row);
						}
					}
				}
			}
			foreach (ReseauPost post in posts)
			{
				if (slugs.TryGetValue(post.Id, out List<string> found) || knownLikers.Contains(post.Id))
				{
					post.LikersKnown = true;
					post.LikerAccounts = found ?? new List<string>();
				}
				if (names.TryGetValue(post.Id, out List<string> people))
				{
					var seen = new HashSet<string>(SplitNames(post.Likeurs), StringComparer.Ordinal);
					var joined = new List<string>(SplitNames(post.Likeurs));
					foreach (string person in people)
					{
						if (seen.Add(person))
						{
							joined.Add(person);
						}
					}
					string likeurs = string.Join("\n", joined);
					post.Likeurs = likeurs.Length <= 2000 ? likeurs : likeurs.Substring(0, 2000);
				}
				if (comments.TryGetValue(post.Id, out List<ReseauConstat> rows))
				{
					post.CommentsKnown = true;
					post.Reactions = FormatReactions(rows);
				}
			}
			return posts;
		}
		catch (JsonException)
		{
			return Array.Empty<ReseauPost>();
		}
	}

	internal static IReadOnlyList<ReseauPost> ParseInstagram(string json)
	{
		return ParseArray(json, Instagram, ReadInstagram);
	}

	private static IReadOnlyList<ReseauPost> ParseArray(string json, string reseau, Func<JsonElement, string, ReseauPost> read)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return Array.Empty<ReseauPost>();
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return Array.Empty<ReseauPost>();
			}
			var list = new List<ReseauPost>();
			foreach (JsonElement item in doc.RootElement.EnumerateArray())
			{
				ReseauPost post = read(item, reseau);
				if (post != null)
				{
					list.Add(post);
				}
			}
			return list;
		}
		catch (JsonException)
		{
			return Array.Empty<ReseauPost>();
		}
	}

	private static void AddLinkedInPerson(JsonElement item, Dictionary<string, List<string>> slugs, Dictionary<string, List<string>> names)
	{
		string postId = ReadString(item, "postId").Trim();
		if (postId.Length == 0)
		{
			return;
		}
		string slug = LinkedInActorCompte(item);
		if (slug.Length > 0)
		{
			AddUnique(slugs, postId, slug);
		}
		string name = LinkedInActorName(item);
		if (name.Length > 0)
		{
			AddUnique(names, postId, name);
		}
	}

	private static void AddLinkedInComment(JsonElement item, Dictionary<string, List<ReseauConstat>> comments)
	{
		string postId = ReadString(item, "postId").Trim();
		ReseauConstat row = ReadLinkedInComment(item);
		if (postId.Length == 0 || row == null)
		{
			return;
		}
		AddComment(comments, postId, row);
	}

	private static ReseauConstat ReadLinkedInComment(JsonElement item)
	{
		string slug = LinkedInActorCompte(item);
		if (slug.Length == 0)
		{
			return null;
		}
		return new ReseauConstat { Type = Commentaire, Compte = slug, Date = LinkedInCommentDate(item) };
	}

	private static void AddComment(Dictionary<string, List<ReseauConstat>> comments, string postId, ReseauConstat row)
	{
		if (!comments.TryGetValue(postId, out List<ReseauConstat> rows))
		{
			rows = new List<ReseauConstat>();
			comments[postId] = rows;
		}
		if (rows.Exists((ReseauConstat existing) => existing.Compte == row.Compte && existing.Date == row.Date))
		{
			return;
		}
		rows.Add(row);
	}

	private static void AddUnique(Dictionary<string, List<string>> map, string postId, string value)
	{
		if (!map.TryGetValue(postId, out List<string> rows))
		{
			rows = new List<string>();
			map[postId] = rows;
		}
		if (!rows.Contains(value))
		{
			rows.Add(value);
		}
	}

	private static string LinkedInActorCompte(JsonElement item)
	{
		foreach (string key in new[] { "actor", "author", "commenter", "profile" })
		{
			if (!item.TryGetProperty(key, out JsonElement person) || person.ValueKind != JsonValueKind.Object)
			{
				continue;
			}
			string url = LinkedInCompte(FirstString(person, "linkedinUrl", "url", "profileUrl"));
			if (url.Length > 0)
			{
				return url;
			}
			string slug = LinkedInCompte(FirstString(person, "publicIdentifier", "publicId"));
			if (slug.Length > 0)
			{
				return slug;
			}
		}
		return LinkedInCompte(FirstString(item, "linkedinUrl", "publicIdentifier"));
	}

	private static string LinkedInActorName(JsonElement item)
	{
		if (item.TryGetProperty("actor", out JsonElement actor))
		{
			string name = FirstString(actor, "name", "fullName");
			if (name.Length > 0)
			{
				return name;
			}
		}
		return FirstString(item, "name", "fullName");
	}

	private static string LinkedInCommentDate(JsonElement item)
	{
		foreach (string key in new[] { "createdAt", "commentedAt", "timestamp" })
		{
			if (TryReadIso(ReadString(item, key), out DateTime utc))
			{
				return FormatIsoParis(ToParisUnspecified(utc, ParisTimeZone()));
			}
		}
		if (TryReadDate(item, "postedAt", "date", out DateTime posted))
		{
			return FormatIsoParis(ToParisUnspecified(posted, ParisTimeZone()));
		}
		return string.Empty;
	}

	private static ReseauPost ReadLinkedIn(JsonElement item, string reseau)
	{
		string id = ReadId(item, "id");
		string url = ReadString(item, "linkedinUrl");
		if (!TryReadDate(item, "postedAt", "date", out DateTime published) && !TryReadTimestamp(item, out published))
		{
			return null;
		}
		if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(url))
		{
			return null;
		}
		return new ReseauPost
		{
			Id = id.Trim(),
			Reseau = reseau,
			Url = url.Trim(),
			PublishedUtc = DateTime.SpecifyKind(published, DateTimeKind.Utc),
			Vignette = ReadLinkedInImage(item),
			Texte = TrimTexte(ReadString(item, "content")),
			Likes = ReadEngagement(item, true),
			Commentaires = ReadEngagement(item, false),
			Likeurs = ReadLikeurs(item),
		};
	}

	private static ReseauPost ReadInstagram(JsonElement item, string reseau)
	{
		string id = ReadId(item, "id");
		string url = ReadString(item, "url");
		if (string.IsNullOrWhiteSpace(url))
		{
			string code = ReadString(item, "shortCode");
			if (!string.IsNullOrWhiteSpace(code))
			{
				url = "https://www.instagram.com/p/" + code.Trim() + "/";
			}
		}
		if (!TryReadIso(ReadString(item, "timestamp"), out DateTime published))
		{
			return null;
		}
		if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(url))
		{
			return null;
		}
		return new ReseauPost
		{
			Id = id.Trim(),
			Reseau = reseau,
			Url = url.Trim(),
			PublishedUtc = DateTime.SpecifyKind(published, DateTimeKind.Utc),
			Vignette = ReadString(item, "displayUrl"),
			Texte = TrimTexte(ReadString(item, "caption")),
			Likes = ReadEngagement(item, true),
			Commentaires = ReadEngagement(item, false),
			Likeurs = ReadLikeurs(item),
			Reactions = FormatReactions(ReadInstagramComments(item, ReadEngagement(item, false), out bool commentsKnown)),
			CommentsKnown = commentsKnown,
		};
	}

	/// <summary>
	/// Compte Instagram (minuscules) depuis une URL, un @ ou un identifiant.
	/// Un lien de publication (/p/, /reel/) n'est pas un compte.
	/// </summary>
	internal static string InstagramCompte(string raw)
	{
		string value = (raw ?? string.Empty).Trim();
		if (value.Length == 0)
		{
			return string.Empty;
		}
		if (value.StartsWith("@", StringComparison.Ordinal))
		{
			value = value.Substring(1).Trim();
		}
		if (value.Contains("instagram.com", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
		{
			string absolute = value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
				? value
				: "https://" + value;
			if (!Uri.TryCreate(absolute, UriKind.Absolute, out Uri uri))
			{
				return string.Empty;
			}
			string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
			if (segments.Length == 0 || InstagramReserved.Contains(segments[0]))
			{
				return string.Empty;
			}
			value = segments[0];
		}
		value = value.Trim().Trim('/').ToLowerInvariant();
		if (value.Length == 0 || value.Length > 30)
		{
			return string.Empty;
		}
		foreach (char c in value)
		{
			bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_';
			if (!ok)
			{
				return string.Empty;
			}
		}
		return value;
	}

	/// <summary>
	/// Identifiant public LinkedIn, en minuscules. Une URL /in/slug, ou un slug déjà normalisé.
	/// Un nom affiché, une page entreprise ou un lien d'autre site n'est pas un compte.
	/// </summary>
	internal static string LinkedInCompte(string raw)
	{
		string value = (raw ?? string.Empty).Trim();
		if (value.Length == 0)
		{
			return string.Empty;
		}
		bool linkedinHost = value.Contains("linkedin.", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("linkedin.com", StringComparison.OrdinalIgnoreCase);
		bool http = value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
		if (linkedinHost || http)
		{
			if (!linkedinHost)
			{
				return string.Empty;
			}
			string absolute = http ? value : "https://" + value;
			if (!Uri.TryCreate(absolute, UriKind.Absolute, out Uri uri) || !uri.Host.Contains("linkedin.", StringComparison.OrdinalIgnoreCase))
			{
				return string.Empty;
			}
			string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
			for (int i = 0; i < segments.Length - 1; i++)
			{
				if (string.Equals(segments[i], "in", StringComparison.OrdinalIgnoreCase))
				{
					return LinkedInSlug(Uri.UnescapeDataString(segments[i + 1]), true);
				}
			}
			return string.Empty;
		}
		return LinkedInSlug(value, false);
	}

	/// <summary>Compte Instagram ou slug LinkedIn, tel qu'il est stocké dans les constats.</summary>
	internal static string CompteCle(string raw)
	{
		string linkedin = LinkedInCompte(raw);
		if (linkedin.Length > 0)
		{
			return linkedin;
		}
		return InstagramCompte(raw);
	}

	private static string LinkedInSlug(string raw, bool forceLower)
	{
		string value = (raw ?? string.Empty).Trim().Trim('/');
		if (!forceLower && !string.Equals(value, value.ToLowerInvariant(), StringComparison.Ordinal))
		{
			return string.Empty;
		}
		if (forceLower)
		{
			value = value.ToLowerInvariant();
		}
		if (value.Length == 0 || value.Length > 100)
		{
			return string.Empty;
		}
		for (int i = 0; i < value.Length; i++)
		{
			char c = value[i];
			bool digit = c >= '0' && c <= '9';
			bool letter = c >= 'a' && c <= 'z';
			bool hyphen = c == '-';
			if (!digit && !letter && !hyphen)
			{
				return string.Empty;
			}
			if (hyphen && (i == 0 || i == value.Length - 1 || value[i - 1] == '-'))
			{
				return string.Empty;
			}
		}
		return value;
	}

	/// <summary>Code /p/CODE/ ou /reel/CODE/, sensible à la casse, tel qu'Instagram le publie.</summary>
	internal static string InstagramShortCode(string url)
	{
		if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri))
		{
			return string.Empty;
		}
		string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < parts.Length - 1; i++)
		{
			if (parts[i] == "p" || parts[i] == "reel" || parts[i] == "reels" || parts[i] == "tv")
			{
				return parts[i + 1];
			}
		}
		return string.Empty;
	}

	/// <summary>Vrai si une ligne like ou commentaire porte une date dans les 7 jours civils, aujourd'hui inclus.</summary>
	internal static bool ReactionsDansSeptJours(string raw, DateTime parisAujourdhui)
	{
		ReseauReactions reactions = ReadReactions(raw);
		foreach (ReseauConstat row in reactions.Likes.Concat(reactions.Commentaires))
		{
			if (DateDansSeptJours(row?.Date, parisAujourdhui))
			{
				return true;
			}
		}
		return false;
	}

	internal static bool DateDansSeptJours(string iso, DateTime parisAujourdhui)
	{
		if (string.IsNullOrWhiteSpace(iso) || iso.Length < 10)
		{
			return false;
		}
		string day = iso.Substring(0, 10);
		string start = parisAujourdhui.Date.AddDays(1 - JoursVolume).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
		string end = parisAujourdhui.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
		return string.Compare(day, start, StringComparison.Ordinal) >= 0
			&& string.Compare(day, end, StringComparison.Ordinal) <= 0;
	}

	internal static ReseauReactions ReadReactions(string raw)
	{
		var likes = new List<ReseauConstat>();
		var comments = new List<ReseauConstat>();
		if (string.IsNullOrWhiteSpace(raw))
		{
			return new ReseauReactions { Likes = likes, Commentaires = comments };
		}
		foreach (string line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			string[] fields = line.Split('\t');
			if (fields.Length < 2)
			{
				continue;
			}
			string type = fields[0].Trim();
			string compte = CompteCle(fields[1]);
			if (compte.Length == 0 || (type != Like && type != Commentaire))
			{
				continue;
			}
			string date = fields.Length >= 3 ? fields[2].Trim() : string.Empty;
			var row = new ReseauConstat { Type = type, Compte = compte, Date = date };
			if (type == Like)
			{
				likes.Add(row);
			}
			else
			{
				comments.Add(row);
			}
		}
		return new ReseauReactions { Likes = likes, Commentaires = comments };
	}

	/// <summary>
	/// Recompose les constats. likers ou comments null : on conserve la liste précédente.
	/// Un like dont l'heure est vide a été vu au premier passage : on n'invente pas son délai.
	/// Un like apparu ensuite reçoit l'heure de ce constat. Les commentaires gardent l'heure publiée.
	/// </summary>
	internal static string MergeReactions(
		string previous,
		IReadOnlyList<string> likers,
		IReadOnlyList<ReseauConstat> comments,
		DateTime observedUtc)
	{
		ReseauReactions prior = ReadReactions(previous);
		var likes = new List<ReseauConstat>();
		if (likers == null)
		{
			likes.AddRange(prior.Likes);
		}
		else
		{
			var known = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (ReseauConstat row in prior.Likes)
			{
				if (!known.ContainsKey(row.Compte))
				{
					known[row.Compte] = row.Date ?? string.Empty;
				}
			}
			bool baseline = prior.Likes.Count == 0;
			string observed = baseline ? string.Empty : FormatIsoParis(ToParisUnspecified(observedUtc, ParisTimeZone()));
			var seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (string raw in likers)
			{
				string compte = CompteCle(raw);
				if (compte.Length == 0 || !seen.Add(compte))
				{
					continue;
				}
				string date = known.TryGetValue(compte, out string stored) ? stored : observed;
				likes.Add(new ReseauConstat { Type = Like, Compte = compte, Date = date ?? string.Empty });
			}
		}
		var commentaires = new List<ReseauConstat>();
		if (comments == null)
		{
			commentaires.AddRange(prior.Commentaires);
		}
		else
		{
			var earliest = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (ReseauConstat row in comments)
			{
				string compte = CompteCle(row?.Compte);
				if (compte.Length == 0)
				{
					continue;
				}
				string date = row.Date ?? string.Empty;
				if (!earliest.TryGetValue(compte, out string stored) || PreferEarlier(date, stored))
				{
					earliest[compte] = date;
				}
			}
			foreach (KeyValuePair<string, string> pair in earliest.OrderBy((KeyValuePair<string, string> pair) => pair.Key, StringComparer.Ordinal))
			{
				commentaires.Add(new ReseauConstat { Type = Commentaire, Compte = pair.Key, Date = pair.Value });
			}
		}
		likes.Sort((ReseauConstat a, ReseauConstat b) => string.Compare(a.Compte, b.Compte, StringComparison.Ordinal));
		return FormatReactions(likes.Concat(commentaires));
	}

	/// <summary>
	/// Une liste plus courte que le compteur de likes est incomplète : on ne la retient pas,
	/// pour relire au passage suivant. Au-dessus du plafond, la liste tronquée est acceptée.
	/// </summary>
	internal static bool LikersListIsComplete(int likes, int found)
	{
		if (likes <= found)
		{
			return true;
		}
		return likes > MaxLikersPerPost;
	}

	/// <summary>Comptes qui ont aimé, groupés par code de publication.</summary>
	internal static Dictionary<string, List<string>> ParseInstagramLikers(string json)
	{
		var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		if (string.IsNullOrWhiteSpace(json))
		{
			return map;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
			{
				return map;
			}
			foreach (JsonElement entry in doc.RootElement.EnumerateArray())
			{
				if (entry.ValueKind != JsonValueKind.Object)
				{
					continue;
				}
				string compte = InstagramCompte(FirstString(entry, "username", "ownerUsername", "userName"));
				if (compte.Length == 0 && entry.TryGetProperty("user", out JsonElement user))
				{
					compte = InstagramCompte(FirstString(user, "username", "ownerUsername"));
				}
				string code = FirstString(entry, "sourceShortCode", "source_shortcode", "postShortcode", "shortCode", "shortcode");
				if (code.Length == 0)
				{
					code = InstagramShortCode(FirstString(entry, "sourcePostUrl", "source_url", "postUrl", "url", "input", "source_input"));
				}
				if (compte.Length == 0)
				{
					continue;
				}
				if (code.Length == 0)
				{
					code = string.Empty;
				}
				if (!map.TryGetValue(code, out List<string> names))
				{
					names = new List<string>();
					map[code] = names;
				}
				if (!names.Contains(compte))
				{
					names.Add(compte);
				}
			}
		}
		catch (JsonException)
		{
			return new Dictionary<string, List<string>>(StringComparer.Ordinal);
		}
		return map;
	}

	internal static string[] SplitNames(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return Array.Empty<string>();
		}
		return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private static int ReadEngagement(JsonElement item, bool likes)
	{
		string[] names = likes
			? new[] { "likesCount", "likeCount", "numLikes", "reactionsCount", "likes" }
			: new[] { "commentsCount", "commentCount", "numComments", "comments" };
		if (TryReadCount(item, names, out int direct))
		{
			return direct;
		}
		if (item.TryGetProperty("engagement", out JsonElement engagement) && TryReadCount(engagement, names, out int nested))
		{
			return nested;
		}
		if (item.TryGetProperty("socialContent", out JsonElement social) && TryReadCount(social, names, out int socialCount))
		{
			return socialCount;
		}
		return 0;
	}

	private static bool TryReadCount(JsonElement item, string[] names, out int count)
	{
		count = 0;
		if (item.ValueKind != JsonValueKind.Object)
		{
			return false;
		}
		foreach (string name in names)
		{
			if (!item.TryGetProperty(name, out JsonElement value))
			{
				continue;
			}
			if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= 0)
			{
				count = number;
				return true;
			}
			if (value.ValueKind == JsonValueKind.String
				&& int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
				&& parsed >= 0)
			{
				count = parsed;
				return true;
			}
			if (value.ValueKind == JsonValueKind.Array)
			{
				count = value.GetArrayLength();
				return true;
			}
		}
		return false;
	}

	private static string ReadLikeurs(JsonElement item)
	{
		var names = new List<string>();
		CollectNames(item, names);
		if (item.TryGetProperty("engagement", out JsonElement engagement))
		{
			CollectNames(engagement, names);
		}
		string joined = string.Join("\n", names);
		return joined.Length <= 2000 ? joined : joined.Substring(0, 2000);
	}

	private static void CollectNames(JsonElement item, List<string> names)
	{
		if (item.ValueKind != JsonValueKind.Object || names.Count >= 100)
		{
			return;
		}
		foreach (string key in new[] { "likes", "likedBy", "likers", "reactions" })
		{
			if (!item.TryGetProperty(key, out JsonElement list) || list.ValueKind != JsonValueKind.Array)
			{
				continue;
			}
			foreach (JsonElement entry in list.EnumerateArray())
			{
				string name = NameOf(entry);
				if (string.IsNullOrWhiteSpace(name) || names.Contains(name))
				{
					continue;
				}
				names.Add(name.Trim());
				if (names.Count >= 100)
				{
					return;
				}
			}
		}
	}

	private static string NameOf(JsonElement entry)
	{
		if (entry.ValueKind == JsonValueKind.String)
		{
			return entry.GetString();
		}
		if (entry.ValueKind != JsonValueKind.Object)
		{
			return string.Empty;
		}
		foreach (string key in new[] { "fullName", "name", "username", "ownerUsername" })
		{
			string value = ReadString(entry, key);
			if (!string.IsNullOrWhiteSpace(value))
			{
				return value;
			}
		}
		if (entry.TryGetProperty("actor", out JsonElement actor))
		{
			return NameOf(actor);
		}
		if (entry.TryGetProperty("owner", out JsonElement owner))
		{
			return NameOf(owner);
		}
		return string.Empty;
	}

	private static string ReadLinkedInImage(JsonElement item)
	{
		if (item.TryGetProperty("postImages", out JsonElement images) && images.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement image in images.EnumerateArray())
			{
				string url = ReadString(image, "url");
				if (!string.IsNullOrWhiteSpace(url))
				{
					return url;
				}
			}
		}
		if (item.TryGetProperty("postVideo", out JsonElement video) && video.ValueKind == JsonValueKind.Object)
		{
			return ReadString(video, "thumbnailUrl");
		}
		return string.Empty;
	}

	private static bool TryReadTimestamp(JsonElement item, out DateTime published)
	{
		published = default;
		if (!item.TryGetProperty("postedAt", out JsonElement posted) || posted.ValueKind != JsonValueKind.Object)
		{
			return false;
		}
		if (!posted.TryGetProperty("timestamp", out JsonElement stamp))
		{
			return false;
		}
		long ms = stamp.ValueKind == JsonValueKind.Number && stamp.TryGetInt64(out long value) ? value : 0;
		if (ms <= 0)
		{
			return false;
		}
		try
		{
			published = DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
			return true;
		}
		catch (ArgumentOutOfRangeException)
		{
			return false;
		}
	}

	private static bool TryReadDate(JsonElement item, string parent, string child, out DateTime published)
	{
		published = default;
		if (!item.TryGetProperty(parent, out JsonElement posted) || posted.ValueKind != JsonValueKind.Object)
		{
			return false;
		}
		return TryReadIso(ReadString(posted, child), out published);
	}

	private static bool TryReadIso(string raw, out DateTime published)
	{
		published = default;
		if (string.IsNullOrWhiteSpace(raw))
		{
			return false;
		}
		if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed))
		{
			return false;
		}
		published = parsed.UtcDateTime;
		return true;
	}

	private static string ReadId(JsonElement item, string name)
	{
		if (!item.TryGetProperty(name, out JsonElement value))
		{
			return string.Empty;
		}
		if (value.ValueKind == JsonValueKind.String)
		{
			return value.GetString() ?? string.Empty;
		}
		if (value.ValueKind == JsonValueKind.Number)
		{
			return value.GetRawText();
		}
		return string.Empty;
	}

	private static string ReadString(JsonElement item, string name)
	{
		if (!item.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
		{
			return string.Empty;
		}
		return value.GetString() ?? string.Empty;
	}

	private static readonly HashSet<string> InstagramReserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"p", "reel", "reels", "stories", "explore", "accounts", "about", "legal", "directory", "tv", "share", "direct"
	};

	private static bool PreferEarlier(string candidate, string stored)
	{
		if (string.IsNullOrEmpty(candidate))
		{
			return false;
		}
		if (string.IsNullOrEmpty(stored))
		{
			return true;
		}
		return string.Compare(candidate, stored, StringComparison.Ordinal) < 0;
	}

	private static string FormatReactions(IEnumerable<ReseauConstat> rows)
	{
		var lines = new List<string>();
		foreach (ReseauConstat row in rows ?? Array.Empty<ReseauConstat>())
		{
			if (row == null)
			{
				continue;
			}
			string compte = CompteCle(row.Compte);
			if (compte.Length == 0 || (row.Type != Like && row.Type != Commentaire))
			{
				continue;
			}
			string date = row.Date ?? string.Empty;
			lines.Add(row.Type + "\t" + compte + "\t" + date);
		}
		string joined = string.Join("\n", lines);
		return joined.Length <= 20000 ? joined : joined.Substring(0, 20000);
	}

	private static List<ReseauConstat> ReadInstagramComments(JsonElement item, int commentsCount, out bool known)
	{
		var rows = new List<ReseauConstat>();
		if (commentsCount == 0)
		{
			known = true;
			return rows;
		}
		if (!TryGetCommentArray(item, out JsonElement list))
		{
			known = false;
			return rows;
		}
		known = true;
		var earliest = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (JsonElement entry in list.EnumerateArray())
		{
			string compte = InstagramCompte(CommentAuthor(entry));
			if (compte.Length == 0)
			{
				continue;
			}
			string date = string.Empty;
			if (TryReadIso(ReadString(entry, "timestamp"), out DateTime utc))
			{
				date = FormatIsoParis(ToParisUnspecified(utc, ParisTimeZone()));
			}
			if (!earliest.TryGetValue(compte, out string stored) || PreferEarlier(date, stored))
			{
				earliest[compte] = date;
			}
		}
		foreach (KeyValuePair<string, string> pair in earliest)
		{
			rows.Add(new ReseauConstat { Type = Commentaire, Compte = pair.Key, Date = pair.Value });
		}
		return rows;
	}

	private static bool TryGetCommentArray(JsonElement item, out JsonElement list)
	{
		list = default;
		if (item.ValueKind != JsonValueKind.Object)
		{
			return false;
		}
		if (item.TryGetProperty("latestComments", out list) && list.ValueKind == JsonValueKind.Array)
		{
			return true;
		}
		if (item.TryGetProperty("comments", out list) && list.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement entry in list.EnumerateArray())
			{
				return entry.ValueKind == JsonValueKind.Object;
			}
			return true;
		}
		return false;
	}

	private static string CommentAuthor(JsonElement entry)
	{
		if (entry.ValueKind != JsonValueKind.Object)
		{
			return string.Empty;
		}
		string direct = FirstString(entry, "ownerUsername", "username", "userUsername");
		if (direct.Length > 0)
		{
			return direct;
		}
		if (entry.TryGetProperty("owner", out JsonElement owner))
		{
			return CommentAuthor(owner);
		}
		if (entry.TryGetProperty("user", out JsonElement user))
		{
			return CommentAuthor(user);
		}
		return string.Empty;
	}

	private static string FirstString(JsonElement item, params string[] names)
	{
		if (item.ValueKind != JsonValueKind.Object)
		{
			return string.Empty;
		}
		foreach (string name in names)
		{
			string value = ReadString(item, name);
			if (!string.IsNullOrWhiteSpace(value))
			{
				return value.Trim();
			}
		}
		return string.Empty;
	}

	private static string TrimTexte(string value)
	{
		string text = (value ?? string.Empty).Trim();
		if (text.Length <= 500)
		{
			return text;
		}
		return text.Substring(0, 500);
	}
}
