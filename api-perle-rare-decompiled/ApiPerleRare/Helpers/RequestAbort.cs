using System;
using System.Threading;

namespace ApiPerleRare.Helpers;

/// <summary>
/// Lie l'abandon du navigateur à l'arrêt d'une lecture SQL.
/// Une réponse terminée normalement ne déclenche pas ce jeton.
/// </summary>
internal static class RequestAbort
{
	internal static void Bind(CancellationToken requestAborted, Action cancel)
	{
		if (cancel == null || !requestAborted.CanBeCanceled)
		{
			return;
		}
		if (requestAborted.IsCancellationRequested)
		{
			Safe(cancel);
			return;
		}
		requestAborted.Register(static state => Safe((Action)state), cancel);
	}

	private static void Safe(Action cancel)
	{
		try
		{
			cancel();
		}
		catch (Exception)
		{
		}
	}
}
