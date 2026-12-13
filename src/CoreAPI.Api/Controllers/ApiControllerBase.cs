using CoreAPI.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace CoreAPI.Api.Controllers;

/// <summary>Turns service <see cref="Result"/>s into HTTP responses the app understands (ProblemDetails, with `errors` for fields).</summary>
[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected IActionResult Respond<T>(Result<T> result, Func<T, IActionResult>? onSuccess = null) =>
        result.IsSuccess ? onSuccess?.Invoke(result.Value!) ?? Ok(result.Value) : Fail(result.Error!);

    protected IActionResult Respond(Result result) => result.IsSuccess ? NoContent() : Fail(result.Error!);

    private ObjectResult Fail(Error e)
    {
        if (e.Fields is { Count: > 0 })
            return (ObjectResult)ValidationProblem(new ValidationProblemDetails(e.Fields.ToDictionary(f => f.Key, f => f.Value)) { Status = StatusCodes.Status400BadRequest });
        var status = e.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.TooLarge => StatusCodes.Status413PayloadTooLarge,
            ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
            ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };
        return Problem(detail: e.Message, statusCode: status);
    }
}
