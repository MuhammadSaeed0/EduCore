using EduCore.Infrastructure.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EduCore.Api.Features;

/// <summary>
/// Lets the action run only when the feature is on for the request's centre (plan, centre choice
/// and centre status). Anything else, including no resolved centre or an unknown key, is refused
/// with 403 <c>feature_disabled</c>. Runs after authorization, so signed-out users still get 401.
/// May be repeated: every listed feature must be on.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequireFeatureAttribute(string key) : Attribute, IAsyncActionFilter
{
    public string Key { get; } = key;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var features = context.HttpContext.RequestServices.GetRequiredService<FeatureService>();
        if (!await features.IsEnabledAsync(Key, context.HttpContext.RequestAborted))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "This feature is not enabled for this centre.",
                Extensions = { ["code"] = "feature_disabled", ["feature"] = Key },
            })
            {
                StatusCode = StatusCodes.Status403Forbidden,
                ContentTypes = { "application/problem+json" },
            };
            return;
        }

        await next();
    }
}
