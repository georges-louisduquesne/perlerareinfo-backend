using System.Threading;
using ApiPerleRare.Helpers;
using Xunit;

namespace ApiPerleRare.Tests;

public class RequestAbortTests
{
	[Fact]
	public void Cancels_when_the_browser_drops_the_call()
	{
		int calls = 0;
		var cts = new CancellationTokenSource();
		RequestAbort.Bind(cts.Token, () => calls++);

		Assert.Equal(0, calls);
		cts.Cancel();
		Assert.Equal(1, calls);
	}

	[Fact]
	public void An_already_dropped_call_cancels_immediately()
	{
		int calls = 0;
		var cts = new CancellationTokenSource();
		cts.Cancel();

		RequestAbort.Bind(cts.Token, () => calls++);

		Assert.Equal(1, calls);
		RequestAbort.Bind(CancellationToken.None, () => calls++);
		Assert.Equal(1, calls);
	}
}
