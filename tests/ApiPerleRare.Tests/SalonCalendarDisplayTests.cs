using System;
using System.Collections.Generic;
using ApiPerleRare.Application.Exchange;
using ApiPerleRare.Controllers;
using Xunit;

namespace ApiPerleRare.Tests;

public class SalonCalendarDisplayTests
{
	[Fact]
	public void Person_label_is_not_a_meeting_title()
	{
		Assert.True(SalonCalendarDisplay.IsPersonLabel("Camille Martin (Perle Rare)"));
		Assert.False(SalonCalendarDisplay.IsPersonLabel("RV chez Perle Rare avec M/Mme MARTIN"));
		Assert.Equal(string.Empty, SalonCalendarDisplay.CleanMeetingTitle("Camille Martin (Perle Rare)", "Camille Martin (Perle Rare)"));
		Assert.Equal(
			"RV chez Perle Rare avec M/Mme MARTIN",
			SalonCalendarDisplay.CleanMeetingTitle("Camille Martin (Perle Rare)", "RV chez Perle Rare avec M/Mme MARTIN"));
		Assert.Equal("Signature", SalonCalendarDisplay.CleanMeetingTitle("Jean Dupont (Perle Rare) - Signature", "Jean Dupont (Perle Rare) - Signature"));
		Assert.True(SalonCalendarDisplay.IsSupportOperationnel("Support opérationnel"));
		Assert.Equal(string.Empty, SalonCalendarDisplay.CleanMeetingTitle("Support opérationnel (Perle Rare)", "Support opérationnel"));
	}

	[Fact]
	public void Picks_the_organizer_appointment_on_the_same_slot()
	{
		DateTime start = new DateTime(2026, 12, 8, 15, 0, 0);
		DateTime end = new DateTime(2026, 12, 8, 16, 0, 0);
		string title = SalonCalendarDisplay.PickMeetingTitle(start, end, "panoramique", "Camille Martin (Perle Rare)", new[]
		{
			new ExchangeAppointmentItem
			{
				Subject = "Congés",
				Start = new DateTime(2026, 12, 8, 0, 0, 0),
				End = new DateTime(2026, 12, 9, 0, 0, 0),
				Location = string.Empty
			},
			new ExchangeAppointmentItem
			{
				Subject = "RV chez Perle Rare avec M/Mme MARTIN",
				Start = start,
				End = end,
				Location = "Vendôme"
			},
			new ExchangeAppointmentItem
			{
				Subject = "Autre point",
				Start = new DateTime(2026, 12, 8, 15, 30, 0),
				End = new DateTime(2026, 12, 8, 16, 0, 0),
				Location = "Dehors"
			}
		});
		Assert.Equal("RV chez Perle Rare avec M/Mme MARTIN", title);
	}

	[Fact]
	public void Loads_each_organizer_once_and_keeps_support_subject()
	{
		DateTime start = new DateTime(2026, 12, 8, 10, 0, 0);
		DateTime end = new DateTime(2026, 12, 8, 11, 0, 0);
		SalonCalendarEvent camille = new SalonCalendarEvent
		{
			Room = "bis",
			Subject = "Camille Martin (Perle Rare)",
			Start = start,
			End = end
		};
		SalonCalendarEvent camilleLater = new SalonCalendarEvent
		{
			Room = "opera",
			Subject = "Camille Martin (Perle Rare)",
			Start = start.AddHours(2),
			End = end.AddHours(2)
		};
		SalonCalendarEvent support = new SalonCalendarEvent
		{
			Room = "panoramique",
			Subject = "Support opérationnel (Perle Rare)",
			Start = start.AddHours(4),
			End = end.AddHours(4)
		};
		int loads = 0;
		SalonCalendarDisplay.ApplyTitles(
			new List<SalonCalendarEvent> { camille, camilleLater, support },
			start.Date,
			start.Date.AddDays(1),
			(email) => null,
			(name) =>
			{
				if (SalonCalendarDisplay.FoldName(name) == SalonCalendarDisplay.FoldName("Camille Martin"))
				{
					return new ConseillerMailbox { Email = "camille@perle-rare.com", Password = "secret", DisplayName = "Camille Martin" };
				}
				if (SalonCalendarDisplay.IsSupportOperationnel(name))
				{
					return new ConseillerMailbox { Email = "support@perle-rare.com", Password = "secret", DisplayName = "Support opérationnel" };
				}
				return null;
			},
			(box, from, to) =>
			{
				loads++;
				if (box.Email == "camille@perle-rare.com")
				{
					return new[]
					{
						new ExchangeAppointmentItem { Subject = "Estimation Martin", Start = start, End = end },
						new ExchangeAppointmentItem { Subject = "Signature", Start = start.AddHours(2), End = end.AddHours(2) }
					};
				}
				return new[]
				{
					new ExchangeAppointmentItem { Subject = "Point hebdo", Start = start.AddHours(4), End = end.AddHours(4) }
				};
			});
		Assert.Equal(2, loads);
		Assert.Equal("Estimation Martin", camille.Title);
		Assert.Equal("Signature", camilleLater.Title);
		Assert.Equal("Support opérationnel (Perle Rare)", support.Subject);
		Assert.Equal("Point hebdo", support.Title);
	}
}
