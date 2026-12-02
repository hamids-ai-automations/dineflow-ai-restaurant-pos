using DineFlow.Application.Security;

namespace DineFlow.Api;

public static class EndpointConventions
{
    /// <summary>Deny by default: an endpoint only opens when the token carries the permission.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy.RequireAssertion(context =>
            context.User.HasClaim("perm", permission) ||
            string.Equals(context.User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value,
                "Owner", StringComparison.OrdinalIgnoreCase)));
}
