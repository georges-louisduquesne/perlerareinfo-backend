using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Catalog;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Controllers;

/// <summary>
/// Yanport listings used by the CRM Métamoteur Recherche tab. Route frozen as <c>/api/Property</c>.
/// </summary>
public class PropertyController : QueryEntitiesController<Property>
{
	private readonly ApplicationDbContext _context;

	public PropertyController(IQueryEntitiesUseCase<Property> query, ApplicationDbContext context)
		: base(query)
	{
		_context = context;
	}

	/// <summary>
	/// Points des biens actuellement sur le marché dans un cadrage serré.
	/// La liste <c>GET /api/Property</c> ne change pas.
	/// </summary>
	[HttpGet("sur-le-marche")]
	public async Task<ActionResult<List<PropertyMarchePoint>>> GetSurLeMarche(
		[FromQuery] double south,
		[FromQuery] double west,
		[FromQuery] double north,
		[FromQuery] double east)
	{
		if (!PropertyMarcheLogic.TryWindow(south, west, north, east, out string error))
		{
			return BadRequest(new { errors = error });
		}
		DateTime onMarketBefore = PropertyMarcheLogic.OnMarketBefore;
		List<PropertyMarchePoint> rows = await _context.Property.AsNoTracking()
			.Where((Property p) => p.PAdresseLat.HasValue && p.PAdresseLon.HasValue
				&& p.PAdresseLat.Value >= south && p.PAdresseLat.Value <= north
				&& p.PAdresseLon.Value >= west && p.PAdresseLon.Value <= east
				&& (p.PDateFin == null || p.PDateFin < onMarketBefore))
			.OrderBy((Property p) => p.PPropertyId)
			.Select((Property p) => new PropertyMarchePoint
			{
				Lat = p.PAdresseLat.Value,
				Lon = p.PAdresseLon.Value
			})
			.Take(PropertyMarcheLogic.QueryTake)
			.ToListAsync();
		return PropertyMarcheLogic.DistinctPoints(rows);
	}

	/// <summary>
	/// Points des biens anciennement sur le marché dans un cadrage serré.
	/// <c>GET sur-le-marche</c> ne change pas.
	/// </summary>
	[HttpGet("anciennement-sur-le-marche")]
	public async Task<ActionResult<List<PropertyMarchePoint>>> GetAnciennementSurLeMarche(
		[FromQuery] double south,
		[FromQuery] double west,
		[FromQuery] double north,
		[FromQuery] double east)
	{
		if (!PropertyMarcheLogic.TryWindow(south, west, north, east, out string error))
		{
			return BadRequest(new { errors = error });
		}
		DateTime onMarketBefore = PropertyMarcheLogic.OnMarketBefore;
		List<PropertyMarchePoint> rows = await _context.Property.AsNoTracking()
			.Where((Property p) => p.PAdresseLat.HasValue && p.PAdresseLon.HasValue
				&& p.PAdresseLat.Value >= south && p.PAdresseLat.Value <= north
				&& p.PAdresseLon.Value >= west && p.PAdresseLon.Value <= east
				&& p.PDateFin != null && p.PDateFin >= onMarketBefore)
			.OrderBy((Property p) => p.PPropertyId)
			.Select((Property p) => new PropertyMarchePoint
			{
				Lat = p.PAdresseLat.Value,
				Lon = p.PAdresseLon.Value
			})
			.Take(PropertyMarcheLogic.QueryTake)
			.ToListAsync();
		return PropertyMarcheLogic.DistinctPoints(rows);
	}

	[HttpGet("{id}")]
	public async Task<ActionResult<Property>> GetProperty(string id)
	{
		Property row = await _context.Property.FindAsync(id);
		if (row == null)
		{
			return NotFound();
		}
		EncodingHelper.FixEncodingInStringProperties(row);
		return row;
	}

	/// <summary>
	/// Autres biens actifs appartenant au même groupe multi-agences (<c>P_DoublonPropertyId</c>)
	/// que le bien demandé (excluant le bien lui-même).
	/// </summary>
	[HttpGet("{id}/doublons")]
	public async Task<ActionResult<List<Property>>> GetPropertyDoublons(string id)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			return new List<Property>();
		}
		string trimmedId = id.Trim();
		Property row = await _context.Property.AsNoTracking().FirstOrDefaultAsync((Property p) => p.PPropertyId == trimmedId);
		if (row == null)
		{
			return NotFound();
		}
		string groupKey = string.IsNullOrWhiteSpace(row.PDoublonPropertyId)
			? row.PPropertyId
			: row.PDoublonPropertyId.Trim();

		List<Property> siblings = await _context.Property
			.AsNoTracking()
			.Where((Property p) =>
				p.PPropertyId != trimmedId
				&& p.PState == 1
				&& p.PDateFin == null
				&& (p.PPropertyId == groupKey || p.PDoublonPropertyId == groupKey))
			.OrderBy((Property p) => p.PPrix)
			.ThenBy((Property p) => p.PDateDebut)
			.ToListAsync();

		foreach (Property s in siblings)
		{
			EncodingHelper.FixEncodingInStringProperties(s);
		}
		return siblings;
	}
}
