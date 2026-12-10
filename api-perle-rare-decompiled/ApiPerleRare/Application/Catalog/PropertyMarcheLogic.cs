using System;
using System.Collections.Generic;
using System.Globalization;

namespace ApiPerleRare.Application.Catalog;

public sealed class PropertyMarchePoint
{
	public double Lat { get; set; }

	public double Lon { get; set; }
}

/// <summary>
/// Biens actuellement sur le marché dans un cadrage serré, pour colorer les parcelles.
/// Une date avant l’an 1000 reste « sur le marché », comme le métamoteur.
/// </summary>
public static class PropertyMarcheLogic
{
	public static readonly DateTime OnMarketBefore = new DateTime(1000, 1, 1);

	/// <summary>Un écran au zoom 16. Deux crans plus bas que l’ancien plafond 0,02°.</summary>
	public const double MaxSpanDegrees = 0.08;

	public const int QueryTake = 4000;

	public const int MaxPoints = 1500;

	public static bool IsOnMarket(DateTime? dateFin)
	{
		return !dateFin.HasValue || dateFin.Value < OnMarketBefore;
	}

	public static bool IsFormerMarket(DateTime? dateFin)
	{
		return dateFin.HasValue && dateFin.Value >= OnMarketBefore;
	}

	public static bool TryWindow(double south, double west, double north, double east, out string error)
	{
		error = "";
		if (!IsFinite(south) || !IsFinite(west) || !IsFinite(north) || !IsFinite(east)
			|| south < -90 || north > 90 || west < -180 || east > 180
			|| south >= north || west >= east)
		{
			error = "Cadrage invalide.";
			return false;
		}
		if (north - south > MaxSpanDegrees || east - west > MaxSpanDegrees)
		{
			error = "Cadrage trop large.";
			return false;
		}
		return true;
	}

	public static List<PropertyMarchePoint> DistinctPoints(IEnumerable<PropertyMarchePoint> raw)
	{
		HashSet<string> seen = new HashSet<string>();
		List<PropertyMarchePoint> list = new List<PropertyMarchePoint>();
		if (raw == null)
		{
			return list;
		}
		foreach (PropertyMarchePoint point in raw)
		{
			if (point == null || !IsFinite(point.Lat) || !IsFinite(point.Lon))
			{
				continue;
			}
			if (Math.Abs(point.Lat) < 1 && Math.Abs(point.Lon) < 1)
			{
				continue;
			}
			double lat = Math.Round(point.Lat, 5);
			double lon = Math.Round(point.Lon, 5);
			string key = lat.ToString("0.00000", CultureInfo.InvariantCulture)
				+ "|"
				+ lon.ToString("0.00000", CultureInfo.InvariantCulture);
			if (!seen.Add(key))
			{
				continue;
			}
			list.Add(new PropertyMarchePoint { Lat = lat, Lon = lon });
			if (list.Count >= MaxPoints)
			{
				break;
			}
		}
		return list;
	}

	private static bool IsFinite(double value)
	{
		return !double.IsNaN(value) && !double.IsInfinity(value);
	}
}
