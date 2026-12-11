using System;
using System.Collections.Generic;
using ApiPerleRare.Application.Doublons;
using Xunit;

namespace ApiPerleRare.Tests;

public class DoublonAutoLogicTests
{
	private static DoublonAutoLogic.Listing Listing(
		string id,
		string parent = "",
		bool isActive = true,
		string cp = "75006",
		string num = "31",
		string rue = "Rue de Seine",
		string tx = "A",
		string type = "Appartement",
		double prix = 2500000,
		double surface = 100.5,
		int? pieces = 4,
		int? chambres = 2,
		int? etage = 4,
		bool? estRecent = false,
		DateTime? debut = null,
		DateTime? fin = null,
		string desc = "",
		string ads = "",
		string annonceurs = "[{\"Name\":\"Barnes\"}]")
	{
		return new DoublonAutoLogic.Listing(
			id,
			parent,
			isActive,
			cp,
			num,
			rue,
			tx,
			type,
			prix,
			surface,
			pieces,
			chambres,
			etage,
			estRecent,
			debut ?? new DateTime(2026, 6, 1),
			fin,
			debut ?? new DateTime(2026, 6, 1),
			desc,
			ads,
			annonceurs);
	}

	[Fact]
	public void Links_unlinked_active_duplicate_to_existing_master_via_shared_portal_ad()
	{
		string sharedAdsA = "[{\"Id\":\"932ed550-e69d-11f1-aba0-5f250c1f2377\",\"Url\":\"https://www.bellesdemeures.com/annonces/vente/tt-2-tb-1-pl-48194/287147989/\"}]";
		string sharedAdsB = "[{\"Id\":\"932ed550-e69d-11f1-aba0-5f250c1f2377\",\"Url\":\"https://www.bellesdemeures.com/annonces/vente/tt-2-tb-1-pl-48194/287147989/\"}]";

		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("master-69c", parent: "", surface: 100, debut: new DateTime(2026, 6, 21), ads: sharedAdsA),
				Listing("child-b8d", parent: "master-69c", surface: 100.5, debut: new DateTime(2026, 11, 23)),
				Listing("orphan-101", parent: "", surface: 100.5, debut: new DateTime(2026, 10, 19), ads: sharedAdsB),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleStrict,
			rejectedPairKeys: null);

		DoublonAutoLogic.AutoGroup group = Assert.Single(plan.Groups);
		Assert.Equal("master-69c", group.MasterId);
		Assert.Equal(new[] { "orphan-101" }, group.ToLinkIds);
		Assert.Equal(1, group.AlreadyLinkedCount);
		Assert.Equal(DoublonAutoLogic.ReasonSharedAd, group.ReasonCode);
		Assert.Equal(DoublonAutoLogic.ConfidenceCertitude, group.Confidence);
		Assert.Equal(1, plan.SharedAdCount);
	}

	[Fact]
	public void Links_orphan_to_existing_master_even_when_matching_only_a_linked_child()
	{
		string sharedText = "Un superbe appartement duplex très lumineux de 116m² situé au 4ème et dernier étage avec ascenseur, belle copropriété de standing datant de la fin du 18ème siècle, vaste salon de 40m².";

		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("master-69c", parent: "", debut: new DateTime(2026, 6, 21), desc: "Description courte différente."),
				Listing("child-b8d", parent: "master-69c", debut: new DateTime(2026, 11, 23), desc: sharedText),
				Listing("orphan-101", parent: "", debut: new DateTime(2026, 10, 19), desc: sharedText),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleStrict,
			rejectedPairKeys: null);

		DoublonAutoLogic.AutoGroup group = Assert.Single(plan.Groups);
		Assert.Equal("master-69c", group.MasterId);
		Assert.Equal(new[] { "orphan-101" }, group.ToLinkIds);
		Assert.Equal(1, group.AlreadyLinkedCount);
	}

	[Fact]
	public void Links_similar_descriptions_despite_prefix_linebreaks_and_m2_formatting()
	{
		string descA = "Paris 6 - Dernier étage - Penthouse. Un superbe appartement duplex très lumineux de 116m² situé au 4ème et dernier étage avec ascenseur, d'une belle copropriété de standing datant de la fin du 18ème siècle. Vaste salon salle à manger de 40m² avec cheminée, cuisine équipée, deux chambres en suite.";
		string descB = "Un superbe appartement duplex très lumineux de 116m2 situé au 4ème et dernier étage avec ascenseur, d'une belle copropriété de standing datant de la fin du 18ème siècle.\r\n\r\nVaste salon salle à manger de 40m2 avec cheminée, cuisine équipée, deux chambres en suite. Honoraires à la charge du vendeur.";

		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("old", debut: new DateTime(2026, 5, 1), desc: descA),
				Listing("new", debut: new DateTime(2026, 10, 1), desc: descB, prix: 2450000),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleStrict,
			rejectedPairKeys: null);

		DoublonAutoLogic.AutoGroup group = Assert.Single(plan.Groups);
		Assert.Equal("old", group.MasterId);
		Assert.Equal(new[] { "new" }, group.ToLinkIds);
		Assert.Equal(DoublonAutoLogic.ReasonAddressText, group.ReasonCode);
		Assert.Equal(1, plan.AddressTextCount);
	}

	[Fact]
	public void Never_mixes_active_and_expired_properties()
	{
		string desc = "Un superbe appartement duplex très lumineux de 116m² situé au 4ème et dernier étage avec ascenseur, belle copropriété de standing fin 18e siècle, vaste salon de 40m² avec cheminée.";

		DoublonAutoLogic.Listing[] rows =
		{
			Listing("active-1", isActive: true, debut: new DateTime(2026, 6, 21), desc: desc),
			Listing("expired-1", isActive: false, debut: new DateTime(2024, 1, 17), fin: new DateTime(2026, 10, 18), desc: desc),
			Listing("expired-2", isActive: false, debut: new DateTime(2026, 1, 24), fin: new DateTime(2026, 1, 24), desc: desc),
		};

		DoublonAutoLogic.AutoPlan activePlan = DoublonAutoLogic.BuildAutoPlan(
			rows,
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleAll,
			rejectedPairKeys: null);
		Assert.Empty(activePlan.Groups);

		DoublonAutoLogic.AutoPlan expiredPlan = DoublonAutoLogic.BuildAutoPlan(
			rows,
			DoublonAutoLogic.ScopeExpired,
			DoublonAutoLogic.RuleAll,
			rejectedPairKeys: null);
		DoublonAutoLogic.AutoGroup grp = Assert.Single(expiredPlan.Groups);
		Assert.Equal("expired-1", grp.MasterId);
		Assert.Equal(new[] { "expired-2" }, grp.ToLinkIds);
	}

	[Fact]
	public void Rejects_different_floors_at_same_address_even_in_address_exact_rule()
	{
		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("etage-1", cp: "75015", num: "33", rue: "Rue Emeriau", prix: 420000, surface: 40, pieces: 2, chambres: 1, etage: 1,
					desc: "Appartement rénové de 39,4 m² carrez dans la Résidence Eiffel Saint Charles construit en 1973 au premier étage."),
				Listing("etage-3", cp: "75015", num: "33", rue: "Rue Emeriau", prix: 420000, surface: 40, pieces: 2, chambres: 1, etage: 3,
					desc: "Votre agence FREDÉLION Convention a le plaisir de vous proposer ce bel appartement au troisième étage."),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleAll,
			rejectedPairKeys: null);

		Assert.Empty(plan.Groups);
	}

	[Fact]
	public void Respects_admin_rejected_pairs_including_transitively()
	{
		string desc = "Bel appartement lumineux traversant de 80m2 au 3e étage avec ascenseur, double séjour, cuisine ouverte aménagée, deux chambres sur cour calme et cave en sous-sol.";
		HashSet<string> rejected = new HashSet<string>(StringComparer.Ordinal)
		{
			DoublonReviewLogic.CanonicalPairKey("a", "c"),
		};

		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("a", debut: new DateTime(2026, 1, 1), desc: desc),
				Listing("b", debut: new DateTime(2026, 2, 1), desc: desc),
				Listing("c", debut: new DateTime(2026, 3, 1), desc: desc),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleAll,
			rejectedPairKeys: rejected);

		DoublonAutoLogic.AutoGroup group = Assert.Single(plan.Groups);
		// a et b fusionnent ensemble, mais c est bloqué car (a, c) est refusé.
		Assert.Equal("a", group.MasterId);
		Assert.Equal(new[] { "b" }, group.ToLinkIds);
	}

	[Fact]
	public void Excludes_new_builds_from_address_exact_rule()
	{
		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("neuf-1", estRecent: true, prix: 450000, surface: 45, pieces: 2, chambres: 1, etage: null,
					desc: "Programme neuf livraison 2027, magnifique 2 pièces de 45m² avec balcon."),
				Listing("neuf-2", estRecent: false, prix: 450000, surface: 45, pieces: 2, chambres: 1, etage: null,
					desc: "VEFA disponible immédiatement, lot n° 14 de 45m² orientation sud."),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleAddressExact,
			rejectedPairKeys: null);

		Assert.Empty(plan.Groups);
	}

	[Fact]
	public void Address_exact_links_two_different_agencies_at_exact_same_address_price_and_specs()
	{
		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("barnes", debut: new DateTime(2024, 1, 17), isActive: false, fin: new DateTime(2026, 10, 18),
					surface: 100.5, etage: 4,
					desc: "Un superbe appartement duplex très lumineux de 116m² au dernier étage avec ascenseur, belle copropriété."),
				Listing("feau", debut: new DateTime(2024, 7, 2), isActive: false, fin: new DateTime(2024, 7, 2),
					surface: 100.05, etage: null,
					desc: "Rue de Seine, dans le quartier des galeristes, au quatrième et dernier étage avec ascenseur; duplex d'environ 116 m²."),
			},
			DoublonAutoLogic.ScopeExpired,
			DoublonAutoLogic.RuleAll,
			rejectedPairKeys: null);

		DoublonAutoLogic.AutoGroup group = Assert.Single(plan.Groups);
		Assert.Equal("barnes", group.MasterId);
		Assert.Equal(new[] { "feau" }, group.ToLinkIds);
		Assert.Equal(DoublonAutoLogic.ReasonAddressExact, group.ReasonCode);
		Assert.Equal(DoublonAutoLogic.ConfidenceElevee, group.Confidence);
	}

	[Fact]
	public void Never_demotes_existing_master_to_create_two_level_chain()
	{
		string desc = "Appartement familial de 120m² traversant au 4ème étage avec ascenseur, séjour double, trois chambres, parquet moulures cheminées, cave et box inclus dans le prix.";

		DoublonAutoLogic.AutoPlan plan = DoublonAutoLogic.BuildAutoPlan(
			new[]
			{
				Listing("master-1", parent: "", debut: new DateTime(2026, 1, 1), desc: desc),
				Listing("child-1", parent: "master-1", debut: new DateTime(2026, 2, 1), desc: desc),
				Listing("master-2", parent: "", debut: new DateTime(2026, 3, 1), desc: desc),
				Listing("child-2", parent: "master-2", debut: new DateTime(2026, 4, 1), desc: desc),
				Listing("orphan-3", parent: "", debut: new DateTime(2026, 5, 1), desc: desc),
			},
			DoublonAutoLogic.ScopeActive,
			DoublonAutoLogic.RuleStrict,
			rejectedPairKeys: null);

		DoublonAutoLogic.AutoGroup group = Assert.Single(plan.Groups);
		Assert.Equal("master-1", group.MasterId);
		Assert.Equal(new[] { "orphan-3" }, group.ToLinkIds);
	}

	[Fact]
	public void ExtractAdKeys_ignores_generic_urls_and_malformed_json()
	{
		Assert.Empty(DoublonAutoLogic.ExtractAdKeys("not-json"));
		Assert.Empty(DoublonAutoLogic.ExtractAdKeys("[{\"Url\":\"https://www.seloger.com/annonces/\"}]"));

		HashSet<string> keys = DoublonAutoLogic.ExtractAdKeys(
			"[{\"Id\":\"932ed550-e69d-11f1-aba0-5f250c1f2377\",\"Url\":\"https://www.bellesdemeures.com/annonces/vente/287147989/?utm=1\"}]");
		Assert.Contains("id:932ed550-e69d-11f1-aba0-5f250c1f2377", keys);
		Assert.Contains("url:bellesdemeures.com/annonces/vente/287147989", keys);
	}

	[Fact]
	public void Batch_reason_round_trip_and_batch_id_validation()
	{
		string batchId = DoublonAutoLogic.CreateBatchId(new DateTime(2026, 12, 10, 17, 5, 12));
		Assert.True(DoublonAutoLogic.IsValidBatchId(batchId));
		Assert.False(DoublonAutoLogic.IsValidBatchId("../drop"));
		Assert.False(DoublonAutoLogic.IsValidBatchId("bad:id"));

		string formatted = DoublonAutoLogic.FormatBatchReason(batchId, DoublonAutoLogic.ReasonSharedAd, DoublonAutoLogic.ScopeExpired);
		Assert.True(DoublonAutoLogic.TryParseBatchReason(formatted, out string parsedBatch, out string parsedReason, out string parsedScope));
		Assert.Equal(batchId, parsedBatch);
		Assert.Equal(DoublonAutoLogic.ReasonSharedAd, parsedReason);
		Assert.Equal(DoublonAutoLogic.ScopeExpired, parsedScope);
	}
}
