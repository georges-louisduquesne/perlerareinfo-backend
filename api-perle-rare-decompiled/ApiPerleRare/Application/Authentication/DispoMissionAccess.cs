namespace ApiPerleRare.Application.Authentication;

/// <summary>
/// CP_DispoMission : chacun bascule la sienne, un administrateur bascule n'importe laquelle.
/// </summary>
internal static class DispoMissionAccess
{
	public static bool CanSwitch(bool isAdmin, int callerId, int targetId)
	{
		return isAdmin || callerId == targetId;
	}
}
