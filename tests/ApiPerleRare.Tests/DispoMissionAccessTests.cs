using ApiPerleRare.Application.Authentication;
using Xunit;

namespace ApiPerleRare.Tests;

public class DispoMissionAccessTests
{
	[Fact]
	public void User_switches_only_their_own_mission_dispo()
	{
		Assert.True(DispoMissionAccess.CanSwitch(isAdmin: false, callerId: 42, targetId: 42));
		Assert.True(DispoMissionAccess.CanSwitch(isAdmin: false, callerId: 0, targetId: 0));
		Assert.False(DispoMissionAccess.CanSwitch(isAdmin: false, callerId: 42, targetId: 1));
		Assert.False(DispoMissionAccess.CanSwitch(isAdmin: false, callerId: 42, targetId: 0));
	}

	[Fact]
	public void Admin_switches_any_mission_dispo()
	{
		Assert.True(DispoMissionAccess.CanSwitch(isAdmin: true, callerId: 42, targetId: 1));
		Assert.True(DispoMissionAccess.CanSwitch(isAdmin: true, callerId: 42, targetId: 42));
	}
}
