using Microsoft.AspNetCore.Authorization;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Infrastructure;

/// <summary>Named authorization policies for what a plain role list cannot express.</summary>
public static class AuthPolicies
{
    /// <summary>
    /// The center's owner: a Teacher or CenterAdmin that is NOT an assistant. Assistants carry
    /// the Teacher role so every ordinary endpoint admits them unchanged; this policy is the
    /// explicit denial for owner-only features such as managing assistant accounts.
    /// </summary>
    public const string CenterOwner = "CenterOwner";

    public static void Configure(AuthorizationOptions options) =>
        options.AddPolicy(CenterOwner, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                !context.User.IsInRole(RoleNames.Assistant) &&
                (context.User.IsInRole(RoleNames.Teacher) || context.User.IsInRole(RoleNames.CenterAdmin))));
}
