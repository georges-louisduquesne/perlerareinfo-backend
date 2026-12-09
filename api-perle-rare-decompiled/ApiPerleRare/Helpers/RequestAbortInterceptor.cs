using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ApiPerleRare.Helpers;

/// <summary>
/// Quand le navigateur coupe une lecture (saisie dans le moteur, par exemple),
/// la requête SQL de cet appel s'arrête au lieu de garder la base occupée.
/// </summary>
internal sealed class RequestAbortInterceptor : DbCommandInterceptor
{
	private readonly IHttpContextAccessor _http;

	public RequestAbortInterceptor(IHttpContextAccessor http)
	{
		_http = http;
	}

	public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
	{
		Bind(command);
		return result;
	}

	public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken)
	{
		Bind(command);
		return new ValueTask<InterceptionResult<DbDataReader>>(result);
	}

	public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
	{
		Bind(command);
		return result;
	}

	public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken)
	{
		Bind(command);
		return new ValueTask<InterceptionResult<object>>(result);
	}

	private void Bind(DbCommand command)
	{
		CancellationToken token = _http.HttpContext?.RequestAborted ?? CancellationToken.None;
		RequestAbort.Bind(token, command.Cancel);
	}
}
