// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Infrastructure/Xping.Providers/VcsIntegration/AzureDevOps/AzureDevOpsApi.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Xping.Providers.Comments;

namespace Xping.Providers.AzureDevOps;

/// <summary>What Azure DevOps requests share: the API version and the headers.</summary>
internal static class AzureDevOpsApi
{
    public const string ApiVersion = "api-version=7.1";

    /// <summary>
    /// A request with the <c>User-Agent</c> and the credential: <c>Bearer</c> when it has JWT form
    /// (<c>System.AccessToken</c>), else <c>Basic</c> with an empty user (a PAT), as Spec 026 §4.2 does for git.
    /// </summary>
    public static HttpRequestMessage Request(HttpMethod method, Uri uri, string token, object? jsonBody = null)
    {
        HttpRequestMessage request = new(method, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(VcsHttpResponse.UserAgent);
        request.Headers.Authorization = IsJwt(token)
            ? new AuthenticationHeaderValue("Bearer", token)
            : new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + token)));

        if (jsonBody is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(jsonBody), Encoding.UTF8, "application/json");

        return request;
    }

    /// <summary>
    /// The token refused, when a success status carries the HTML sign-in page (documented as a 203); else
    /// <see langword="null"/>. A redirect to the page isn't followed and is already a failure.
    /// </summary>
    public static VcsCallFailure? SignInPage(HttpResponseMessage response, string operation) =>
        response.IsSuccessStatusCode
            && (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation
                || response.Content.Headers.ContentType?.MediaType == "text/html")
            ? new VcsCallFailure(
                VcsFailureKind.Unauthorized,
                $"{operation} returned the Azure DevOps sign-in page (HTTP {(int)response.StatusCode})",
                (int)response.StatusCode,
                null)
            : null;

    /// <summary>Three non-empty base64url parts joined by dots: a JWT. A PAT is one base32 or base64 run.</summary>
    public static bool IsJwt(string token)
    {
        string[] parts = token.Split('.');
        return parts.Length == 3 && parts.All(part => part.Length > 0 && part.All(IsBase64Url));
    }

    private static bool IsBase64Url(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
}
