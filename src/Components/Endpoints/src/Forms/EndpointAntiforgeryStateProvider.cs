// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Components.Endpoints.Forms;

internal class EndpointAntiforgeryStateProvider(IAntiforgery antiforgery) : DefaultAntiforgeryStateProvider()
{
    private HttpContext? _context;
    private bool _canGenerateToken;

    internal void SetRequestContext(HttpContext context)
    {
        _context = context;
        _canGenerateToken = context.Items.ContainsKey(MiddlewareInvokedKeys.Antiforgery);
    }

    public override AntiforgeryRequestToken? GetAntiforgeryToken() => GetAntiforgeryToken(forPersistence: false);

    protected override AntiforgeryRequestToken? GetAntiforgeryTokenForPersistence() => GetAntiforgeryToken(forPersistence: true);

    // Cross-site navigations don't send the SameSite=Strict antiforgery cookie, so issuing a new one would
    // invalidate forms already open in other tabs. Only a form rendered before the response starts may do that.
    internal static bool IsCrossSiteGet(HttpRequest request)
        => HttpMethods.IsGet(request.Method) && request.Headers["Sec-Fetch-Site"] == "cross-site";

    private AntiforgeryRequestToken? GetAntiforgeryToken(bool forPersistence)
    {
        if (_context == null)
        {
            // We're in an interactive context. Use the token persisted during static rendering.
            return _currentToken;
        }

        if (_currentToken == null && _canGenerateToken)
        {
            // We already have a callback setup to generate the token when the response starts if needed.
            // If we need the tokens before we start streaming the response, we'll generate and store them;
            // otherwise we'll just retrieve them.
            // In case there are no tokens available, we are going to return null and no-op.
            var isCrossSiteGet = IsCrossSiteGet(_context.Request);
            var canStoreTokens = !_context.Response.HasStarted && !(forPersistence && isCrossSiteGet);
            var tokens = canStoreTokens ? antiforgery.GetAndStoreTokens(_context) : antiforgery.GetTokens(_context);
            // A cookie token here means a new cookie is required, which this response won't send.
            if (tokens.RequestToken is null || (!canStoreTokens && isCrossSiteGet && tokens.CookieToken is not null))
            {
                return null;
            }

            _currentToken = new AntiforgeryRequestToken(tokens.RequestToken, tokens.FormFieldName);
        }

        return _currentToken;
    }

    internal void DisableTokenGeneration() => _canGenerateToken = false;
}
