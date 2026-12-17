using System;
using ApiPerleRare.Application.Events;
using Xunit;

namespace ApiPerleRare.Tests;

public class PastOnlyEventDatesTests
{
	static readonly DateTime Now = new DateTime(2026, 12, 17, 23, 30, 0, DateTimeKind.Utc);

	[Theory]
	[InlineData("TEL IN", true)]
	[InlineData("tel out", true)]
	[InlineData("MAIL IN", true)]
	[InlineData("MAIL OUT", true)]
	[InlineData("WA IN", true)]
	[InlineData("WA OUT", true)]
	[InlineData("WHATS APP IN", true)]
	[InlineData("whats   app out", true)]
	[InlineData("CR VISITE", true)]
	[InlineData("RV PROSPECT", false)]
	[InlineData("RV VISITE CLIENT", false)]
	[InlineData("SMS OUT", false)]
	[InlineData("", false)]
	[InlineData(null, false)]
	public void Forbids_future_only_for_logged_exchanges_and_visit_reports(string type, bool expected)
	{
		Assert.Equal(expected, PastOnlyEventDates.ForbidsFuture(type));
	}

	[Fact]
	public void Paris_day_allows_late_today_and_rejects_tomorrow()
	{
		Assert.Equal(new DateTime(2026, 12, 18), PastOnlyEventDates.ParisToday(Now));
		Assert.False(PastOnlyEventDates.IsAfterToday(new DateTime(2026, 12, 18, 0, 10, 0), Now));
		Assert.False(PastOnlyEventDates.IsAfterToday(new DateTime(2026, 12, 17, 22, 0, 0), Now));
		Assert.True(PastOnlyEventDates.IsAfterToday(new DateTime(2026, 12, 19, 9, 0, 0), Now));
	}

	[Fact]
	public void Create_rejects_a_future_day_for_these_types_only()
	{
		DateTime tomorrow = new DateTime(2026, 12, 19, 11, 0, 0);
		DateTime today = new DateTime(2026, 12, 18, 8, 0, 0);

		Assert.True(PastOnlyEventDates.RejectsNew("CR VISITE", tomorrow, Now));
		Assert.True(PastOnlyEventDates.RejectsNew("WHATS APP OUT", tomorrow, Now));
		Assert.False(PastOnlyEventDates.RejectsNew("MAIL IN", today, Now));
		Assert.False(PastOnlyEventDates.RejectsNew("RV TEL PROSPECT", tomorrow, Now));
	}

	[Fact]
	public void Update_keeps_an_unchanged_future_day_and_rejects_a_move_forward()
	{
		DateTime stored = new DateTime(2026, 12, 20, 10, 0, 0);
		DateTime sameDayLater = new DateTime(2026, 12, 20, 18, 30, 0);
		DateTime nextDay = new DateTime(2026, 12, 21, 10, 0, 0);
		DateTime broughtBack = new DateTime(2026, 12, 18, 9, 0, 0);

		Assert.False(PastOnlyEventDates.RejectsChange("TEL IN", sameDayLater, stored, Now));
		Assert.True(PastOnlyEventDates.RejectsChange("TEL IN", nextDay, stored, Now));
		Assert.False(PastOnlyEventDates.RejectsChange("TEL OUT", broughtBack, stored, Now));
		Assert.False(PastOnlyEventDates.RejectsChange("RV PROSPECT", nextDay, stored, Now));
	}
}
