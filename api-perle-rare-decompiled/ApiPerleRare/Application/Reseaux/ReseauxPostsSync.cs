using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Controllers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ApiPerleRare.Application.Reseaux;

internal static class ReseauxPostsSync
{
	private const string LinkedInActor = "harvestapi~linkedin-company-posts";

	private const string InstagramActor = "apify~instagram-post-scraper";

	private const string InstagramLikersActor = "publicsignallabs~instagram-likers-scraper";

	internal static async Task<string> RefreshAsync(ApplicationDbContext db, IConfiguration configuration, CancellationToken cancellationToken)
	{
		string token = PersonLookupController.ReadApifyToken(configuration);
		if (string.IsNullOrWhiteSpace(token))
		{
			return "Jeton Apify absent.";
		}
		using var http = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(120)
		};
		Task<string> linkedInTask = RunActor(http, token, LinkedInActor, new
		{
			targetUrls = new[] { "https://www.linkedin.com/company/630756/" },
			maxPosts = ReseauxSociauxLogic.PostsPerNetwork,
			postedLimit = "any",
			includeQuotePosts = false,
			includeReposts = false,
			scrapeReactions = true,
			maxReactions = ReseauxSociauxLogic.MaxLikersPerPost,
			scrapeComments = true,
			maxComments = ReseauxSociauxLogic.MaxLikersPerPost,
			contextCountry = "FR"
		}, 100, cancellationToken);
		Task<string> instagramTask = RunActor(http, token, InstagramActor, new
		{
			username = new[] { "perlerareimmobilier" },
			resultsLimit = ReseauxSociauxLogic.PostsPerNetwork,
			skipPinnedPosts = true,
			dataDetailLevel = "detailedData"
		}, 50, cancellationToken);
		string linkedInJson = await Safe(linkedInTask);
		string instagramJson = await Safe(instagramTask);
		var posts = new List<ReseauPost>();
		if (linkedInJson != null)
		{
			posts.AddRange(ReseauxSociauxLogic.ParseLinkedIn(linkedInJson));
		}
		if (instagramJson != null)
		{
			posts.AddRange(ReseauxSociauxLogic.ParseInstagram(instagramJson));
		}
		if (posts.Count == 0 && linkedInJson == null && instagramJson == null)
		{
			return "Publications LinkedIn et Instagram indisponibles.";
		}
		TimeZoneInfo paris = ReseauxSociauxLogic.ParisTimeZone();
		DateTime nowParis = ReseauxSociauxLogic.ToParisUnspecified(DateTime.UtcNow, paris);
		foreach (ReseauPost post in posts)
		{
			DateTime published = ReseauxSociauxLogic.ToParisUnspecified(post.PublishedUtc, paris);
			PublicationsReseaux row = await db.PublicationsReseaux.FirstOrDefaultAsync(
				(PublicationsReseaux p) => p.PubReseau == post.Reseau && p.PubPostId == post.Id,
				cancellationToken);
			if (row == null)
			{
				db.PublicationsReseaux.Add(new PublicationsReseaux
				{
					PubPostId = post.Id,
					PubReseau = post.Reseau,
					PubUrl = post.Url,
					PubDatePublication = published,
					PubVignette = post.Vignette ?? string.Empty,
					PubTexte = post.Texte ?? string.Empty,
					PubMaj = nowParis
				});
			}
			else
			{
				row.PubUrl = post.Url;
				row.PubDatePublication = published;
				row.PubVignette = post.Vignette ?? string.Empty;
				row.PubTexte = post.Texte ?? string.Empty;
				row.PubMaj = nowParis;
			}
		}
		if (ReseauxSociauxLogic.SyncCoversBothNetworks(linkedInJson != null, instagramJson != null))
		{
			int unix = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			AdminVersions stamp = await db.AdminVersions.FirstOrDefaultAsync((AdminVersions v) => v.AvParamName == ReseauxSociauxLogic.SyncParam, cancellationToken);
			if (stamp == null)
			{
				db.AdminVersions.Add(new AdminVersions
				{
					AvParamName = ReseauxSociauxLogic.SyncParam,
					AvVersion = unix
				});
			}
			else
			{
				stamp.AvVersion = unix;
			}
		}
		await ApplyInstagramConstats(db, http, token, posts, cancellationToken);
		await db.SaveChangesAsync(cancellationToken);
		await ReseauxEngagementStore.SaveAsync(db, posts, cancellationToken);
		if (linkedInJson == null && instagramJson == null)
		{
			return "Publications indisponibles.";
		}
		if (linkedInJson == null)
		{
			return "Publications LinkedIn indisponibles.";
		}
		if (instagramJson == null)
		{
			return "Publications Instagram indisponibles.";
		}
		return string.Empty;
	}

	/// <summary>
	/// Relie les likes Instagram et LinkedIn aux comptes, et les commentaires à leur heure de publication.
	/// Les likes Instagram ne sont relus que si le compteur a changé ou qu'aucun compte n'est encore connu.
	/// Une liste plus courte que le compteur est écartée : le compteur stocké ne bouge pas, le prochain passage relit.
	/// Ni Instagram ni LinkedIn ne donnent l'heure du like : on retient l'heure du constat, sauf au premier passage.
	/// </summary>
	private static async Task ApplyInstagramConstats(ApplicationDbContext db, HttpClient http, string token, List<ReseauPost> posts, CancellationToken cancellationToken)
	{
		var instagram = posts.Where((ReseauPost post) => post != null && post.Reseau == ReseauxSociauxLogic.Instagram && !string.IsNullOrWhiteSpace(post.Id)).ToList();
		var linkedin = posts.Where((ReseauPost post) => post != null && post.Reseau == ReseauxSociauxLogic.LinkedIn && !string.IsNullOrWhiteSpace(post.Id)).ToList();
		if (instagram.Count == 0 && linkedin.Count == 0)
		{
			return;
		}
		Dictionary<string, ReseauEngagement> previous = await ReseauxEngagementStore.LoadAsync(db, cancellationToken);
		var urls = new List<string>();
		foreach (ReseauPost post in instagram)
		{
			ReseauEngagement prior = ReseauxEngagementStore.Of(previous, post.Reseau, post.Id);
			if (prior.Likes != post.Likes || string.IsNullOrWhiteSpace(prior.Likeurs))
			{
				if (!string.IsNullOrWhiteSpace(post.Url))
				{
					urls.Add(post.Url);
				}
			}
		}
		Dictionary<string, List<string>> byCode = null;
		if (urls.Count > 0)
		{
			string json = await Safe(RunActor(http, token, InstagramLikersActor, new
			{
				posts = urls,
				resultsLimit = urls.Count * ReseauxSociauxLogic.MaxLikersPerPost
			}, 50, cancellationToken));
			if (json != null)
			{
				byCode = ReseauxSociauxLogic.ParseInstagramLikers(json);
				if (urls.Count == 1
					&& byCode.TryGetValue(string.Empty, out List<string> loose))
				{
					string only = ReseauxSociauxLogic.InstagramShortCode(urls[0]);
					if (only.Length > 0 && !byCode.ContainsKey(only))
					{
						byCode[only] = loose;
					}
				}
			}
		}
		DateTime observed = DateTime.UtcNow;
		foreach (ReseauPost post in instagram)
		{
			ReseauEngagement prior = ReseauxEngagementStore.Of(previous, post.Reseau, post.Id);
			bool wanted = urls.Contains(post.Url);
			IReadOnlyList<string> likers = null;
			string code = ReseauxSociauxLogic.InstagramShortCode(post.Url);
			if (byCode != null && code.Length > 0 && byCode.TryGetValue(code, out List<string> found))
			{
				likers = found;
			}
			if (wanted && likers != null && !ReseauxSociauxLogic.LikersListIsComplete(post.Likes, likers.Count))
			{
				likers = null;
			}
			if (wanted && likers == null)
			{
				post.Likes = prior.Likes;
			}
			IReadOnlyList<ReseauConstat> comments = post.CommentsKnown
				? ReseauxSociauxLogic.ReadReactions(post.Reactions).Commentaires
				: null;
			post.Reactions = ReseauxSociauxLogic.MergeReactions(prior.Reactions, likers, comments, observed);
			if (likers != null)
			{
				post.Likeurs = string.Join("\n", likers);
			}
			else if (!string.IsNullOrWhiteSpace(prior.Likeurs))
			{
				post.Likeurs = prior.Likeurs;
			}
		}
		foreach (ReseauPost post in linkedin)
		{
			ReseauEngagement prior = ReseauxEngagementStore.Of(previous, post.Reseau, post.Id);
			IReadOnlyList<string> likers = post.LikersKnown
				? (IReadOnlyList<string>)(post.LikerAccounts ?? new List<string>())
				: null;
			if (likers != null && !ReseauxSociauxLogic.LikersListIsComplete(post.Likes, likers.Count))
			{
				likers = null;
				post.Likes = prior.Likes;
				if (!string.IsNullOrWhiteSpace(prior.Likeurs))
				{
					post.Likeurs = prior.Likeurs;
				}
			}
			else if (!post.LikersKnown && !string.IsNullOrWhiteSpace(prior.Likeurs))
			{
				post.Likeurs = prior.Likeurs;
			}
			IReadOnlyList<ReseauConstat> comments = post.CommentsKnown
				? ReseauxSociauxLogic.ReadReactions(post.Reactions).Commentaires
				: null;
			post.Reactions = ReseauxSociauxLogic.MergeReactions(prior.Reactions, likers, comments, observed);
		}
	}

	private static async Task<string> Safe(Task<string> task)
	{
		try
		{
			return await task;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static async Task<string> RunActor(HttpClient http, string token, string actorId, object input, int timeoutSeconds, CancellationToken cancellationToken)
	{
		string url = "https://api.apify.com/v2/acts/" + actorId + "/run-sync-get-dataset-items?timeout=" + timeoutSeconds + "&memory=512";
		using var request = new HttpRequestMessage(HttpMethod.Post, url);
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		request.Content = JsonContent.Create(input);
		using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
		string body = await response.Content.ReadAsStringAsync(cancellationToken);
		if (!response.IsSuccessStatusCode)
		{
			throw new InvalidOperationException("Lecture des publications indisponible.");
		}
		return body;
	}
}
