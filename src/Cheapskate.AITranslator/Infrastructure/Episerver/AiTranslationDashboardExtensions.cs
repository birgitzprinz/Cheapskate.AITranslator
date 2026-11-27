using Hangfire;
using Hangfire.Dashboard;
using Hangfire.States;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace Cheapskate.AITranslator.Infrastructure.Episerver;

public static class AiTranslationDashboardExtensions
{
    public const string DashboardPath = "/episerver/backoffice/ai-translator-jobs";

    public static IApplicationBuilder UseCheapskateAiTranslatorDashboard(
        this IApplicationBuilder app,
        string dashboardPath = DashboardPath)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(dashboardPath);
        return app.UseHangfireDashboard(dashboardPath, new DashboardOptions
        {
            Authorization = [new CmsAdministratorDashboardAuthorizationFilter()],
            IsReadOnlyFunc = CmsAdministratorDashboardAuthorizationFilter.IsReadOnly
        });
    }

    private sealed class CmsAdministratorDashboardAuthorizationFilter : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context)
        {
            var httpContext = context.GetHttpContext();
            if (!IsCmsAdministrator(httpContext.User))
                return false;

            var request = httpContext.Request;
            if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                return true;

            if (!HttpMethods.IsPost(request.Method))
                return false;

            return IsFailedJobRequeueCommand(context, request.Path.Value ?? string.Empty);
        }

        public static bool IsReadOnly(DashboardContext context)
        {
            var httpContext = context.GetHttpContext();
            if (!IsCmsAdministrator(httpContext.User))
                return true;

            var path = httpContext.Request.Path.Value ?? string.Empty;
            if ((HttpMethods.IsGet(httpContext.Request.Method) || HttpMethods.IsHead(httpContext.Request.Method))
                && EndsWithRoute(path, "/jobs/failed"))
                return false;

            if ((HttpMethods.IsGet(httpContext.Request.Method) || HttpMethods.IsHead(httpContext.Request.Method))
                && TryGetRouteId(path, "/jobs/details/", out var jobId)
                && IsFailedJob(context, jobId))
            {
                return false;
            }

            return !HttpMethods.IsPost(httpContext.Request.Method)
                || !IsFailedJobRequeueCommand(context, path);
        }

        private static bool IsCmsAdministrator(ClaimsPrincipal user) =>
            user.Identity?.IsAuthenticated == true
            && (user.IsInRole("CmsAdmins") || user.IsInRole("Administrators"));

        private static bool IsFailedJob(DashboardContext context, string jobId)
        {
            using var connection = context.Storage.GetConnection();
            return string.Equals(
                connection.GetStateData(jobId)?.Name,
                FailedState.StateName,
                StringComparison.Ordinal);
        }

        private static bool IsFailedJobRequeueCommand(DashboardContext context, string path) =>
            EndsWithRoute(path, "/jobs/failed/requeue")
            || (TryGetRouteId(path, "/jobs/actions/requeue/", out var jobId)
                && IsFailedJob(context, jobId));

        private static bool EndsWithRoute(string path, string route) =>
            path.Equals(route, StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(route, StringComparison.OrdinalIgnoreCase);

        private static bool TryGetRouteId(string path, string routePrefix, out string jobId)
        {
            var start = path.LastIndexOf(routePrefix, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                jobId = string.Empty;
                return false;
            }

            jobId = Uri.UnescapeDataString(path[(start + routePrefix.Length)..].Trim('/'));
            return jobId.Length > 0 && !jobId.Contains('/');
        }
    }
}
