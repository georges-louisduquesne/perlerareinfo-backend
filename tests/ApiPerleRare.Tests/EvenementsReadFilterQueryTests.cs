using System;
using System.Linq;
using ApiPerleRare.Application.Events;
using ApiPerleRare.Controllers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ApiPerleRare.Tests;

/// <summary>
/// GET Evenements/{id} projetait d'abord en EvenementsEx, puis filtrait le périmètre
/// du conseiller. EF ne traduit pas ERefContactNavigation sur cette projection : 500,
/// le popin ne peut pas relire l'évènement et ne se ferme pas. Un admin n'applique pas le filtre.
/// </summary>
public class EvenementsReadFilterQueryTests
{
	[Fact]
	public void Role_filter_after_the_list_projection_cannot_be_translated()
	{
		using ApplicationDbContext ctx = Create();
		IQueryable<EvenementsEx> broken = ctx.Evenements.AsNoTracking()
			.Select(EvenementsListShape.Project)
			.Where((EvenementsEx e) => e.ERefContact == null || e.ERefContact == 0u
				|| e.ERefContactNavigation.CApporteur == "ADAVOLI"
				|| e.ERefContactNavigation.C2emeApporteur == "ADAVOLI"
				|| e.ERefContactNavigation.CNegociateur == "ADAVOLI"
				|| e.ERefContactNavigation.C2emeNegociateur == "ADAVOLI"
				|| e.ERefContactNavigation.CNomFamilleConseiller == "ADAVOLI"
				|| e.ERefContactNavigation.C2emeConseiller == "ADAVOLI");

		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => broken.ToQueryString());
		Assert.Contains("could not be translated", ex.Message);
	}

	[Fact]
	public void Role_filter_before_the_list_projection_reads_one_event_for_a_conseiller()
	{
		using ApplicationDbContext ctx = Create();
		string sql = ListEvenementsExUseCase.ProjectForCaller(ctx.Evenements.AsNoTracking(), "ADAVOLI", true)
			.Where((EvenementsEx e) => e.ERefEvenement == 511640)
			.ToQueryString();

		Assert.Contains("contacts_recherche", sql, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("C_NomFamilleConseiller", sql);
		Assert.Contains("ADAVOLI", sql);
		Assert.Contains("B_Adresse", sql);
		Assert.Contains("511640", sql);
	}

	[Fact]
	public void Admin_list_skips_the_role_filter()
	{
		using ApplicationDbContext ctx = Create();
		string sql = ListEvenementsExUseCase.ProjectForCaller(ctx.Evenements.AsNoTracking(), "ADAVOLI", false)
			.Where((EvenementsEx e) => e.ERefEvenement == 511640)
			.ToQueryString();

		Assert.Contains("B_Adresse", sql);
		Assert.DoesNotContain("contacts_recherche", sql, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("ADAVOLI", sql);
	}

	[Fact]
	public void Empty_login_filter_stays_translatable()
	{
		using ApplicationDbContext ctx = Create();
		string sql = ListEvenementsExUseCase.ProjectForCaller(ctx.Evenements.AsNoTracking(), "", true)
			.ToQueryString();

		Assert.Contains("B_Adresse", sql);
		Assert.DoesNotContain("contacts_recherche", sql, StringComparison.OrdinalIgnoreCase);
	}

	private static ApplicationDbContext Create()
	{
		DbContextOptions<ApplicationDbContext> options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseMySql(
				"Server=127.0.0.1;Database=perle;User=x;Password=x",
				ServerVersion.Parse("10.5.23-mariadb"))
			.Options;
		return new ApplicationDbContext(options);
	}
}
