using System;
using System.Collections.Generic;
using ApiPerleRare.Application.Catalog;
using Xunit;

namespace ApiPerleRare.Tests;

public class PropertyMarcheTests
{
	[Fact]
	public void On_market_keeps_null_and_sentinel_dates()
	{
		Assert.True(PropertyMarcheLogic.IsOnMarket(null));
		Assert.True(PropertyMarcheLogic.IsOnMarket(new DateTime(1, 1, 1)));
		Assert.True(PropertyMarcheLogic.IsOnMarket(new DateTime(999, 12, 31)));
		Assert.False(PropertyMarcheLogic.IsOnMarket(new DateTime(1000, 1, 1)));
		Assert.False(PropertyMarcheLogic.IsOnMarket(new DateTime(2026, 3, 1)));
		Assert.False(PropertyMarcheLogic.IsFormerMarket(null));
		Assert.False(PropertyMarcheLogic.IsFormerMarket(new DateTime(999, 12, 31)));
		Assert.True(PropertyMarcheLogic.IsFormerMarket(new DateTime(1000, 1, 1)));
		Assert.True(PropertyMarcheLogic.IsFormerMarket(new DateTime(2026, 3, 1)));
	}

	[Fact]
	public void Window_rejects_an_inverted_or_oversized_frame()
	{
		Assert.Equal(0.08, PropertyMarcheLogic.MaxSpanDegrees);
		Assert.True(PropertyMarcheLogic.TryWindow(48.86, 2.33, 48.87, 2.34, out string ok));
		Assert.Equal("", ok);
		Assert.True(PropertyMarcheLogic.TryWindow(48.86, 2.33, 48.91, 2.38, out string zoom16));
		Assert.Equal("", zoom16);
		Assert.False(PropertyMarcheLogic.TryWindow(48.87, 2.33, 48.86, 2.34, out string inverted));
		Assert.Equal("Cadrage invalide.", inverted);
		Assert.False(PropertyMarcheLogic.TryWindow(48.80, 2.30, 48.90, 2.34, out string wide));
		Assert.Equal("Cadrage trop large.", wide);
	}

	[Fact]
	public void Distinct_points_drop_duplicates_and_the_null_island()
	{
		List<PropertyMarchePoint> points = PropertyMarcheLogic.DistinctPoints(new[]
		{
			new PropertyMarchePoint { Lat = 48.867001, Lon = 2.329004 },
			new PropertyMarchePoint { Lat = 48.867004, Lon = 2.329001 },
			new PropertyMarchePoint { Lat = 0, Lon = 0 },
			new PropertyMarchePoint { Lat = 48.87012, Lon = 2.33155 },
		});
		Assert.Equal(2, points.Count);
		Assert.Equal(48.867, points[0].Lat);
		Assert.Equal(2.329, points[0].Lon);
		Assert.Equal(48.87012, points[1].Lat);
	}
}
