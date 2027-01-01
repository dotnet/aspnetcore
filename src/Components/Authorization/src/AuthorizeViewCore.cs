// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.Authorization;

/// <summary>
/// A base class for components that display differing content depending on the user's authorization status.
/// </summary>
[CacheBehavior(CacheBehavior.Throw)]
[CacheCondition(CacheVaryBy.User)]
public abstract class AuthorizeViewCore : ComponentBase
{
    private AuthenticationState? currentAuthenticationState;
    private AuthorizationResult? currentAuthorizationResult;
    private CancellationTokenSource? authorizationCts;

    /// <summary>
    /// The content that will be displayed if the user is authorized.
    /// </summary>
    [Parameter] public RenderFragment<AuthenticationState>? ChildContent { get; set; }

    /// <summary>
    /// The content that will be displayed if the user is not authorized.
    /// If you specify a value for this parameter, do not also specify a value for <see cref="AuthorizationFailed"/>.
    /// </summary>
    [Parameter] public RenderFragment<AuthenticationState>? NotAuthorized { get; set; }

    /// <summary>
    /// The content that will be displayed if the user is not authorized, with access to the
    /// <see cref="AuthorizationResult"/> in addition to the <see cref="Authorization.AuthenticationState"/>.
    /// If you specify a value for this parameter, do not also specify a value for <see cref="NotAuthorized"/>.
    /// </summary>
    [Parameter] public RenderFragment<AuthorizationFailedContext>? AuthorizationFailed { get; set; }

    /// <summary>
    /// The content that will be displayed if the user is authorized.
    /// If you specify a value for this parameter, do not also specify a value for <see cref="ChildContent"/>.
    /// </summary>
    [Parameter] public RenderFragment<AuthenticationState>? Authorized { get; set; }

    /// <summary>
    /// The content that will be displayed while asynchronous authorization is in progress.
    /// </summary>
    [Parameter] public RenderFragment? Authorizing { get; set; }

    /// <summary>
    /// The resource to which access is being controlled.
    /// </summary>
    [Parameter] public object? Resource { get; set; }

    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    [Inject] private IAuthorizationPolicyProvider AuthorizationPolicyProvider { get; set; } = default!;

    [Inject] private IAuthorizationService AuthorizationService { get; set; } = default!;

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        // We're using the same sequence number for each of the content items here
        // so that we can update existing instances if they are the same shape
        if (currentAuthorizationResult == null)
        {
            builder.AddContent(0, Authorizing);
        }
        else if (currentAuthorizationResult.Succeeded)
        {
            var authorized = Authorized ?? ChildContent;
            builder.AddContent(0, authorized?.Invoke(currentAuthenticationState!));
        }
        else if (AuthorizationFailed != null)
        {
            builder.AddContent(0, AuthorizationFailed(new AuthorizationFailedContext(currentAuthenticationState!, currentAuthorizationResult)));
        }
        else
        {
            builder.AddContent(0, NotAuthorized?.Invoke(currentAuthenticationState!));
        }
    }

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        // We allow 'ChildContent' for convenience in basic cases, and 'Authorized' for symmetry
        // with 'NotAuthorized' in other cases. Besides naming, they are equivalent. To avoid
        // confusion, explicitly prevent the case where both are supplied.
        if (ChildContent != null && Authorized != null)
        {
            throw new InvalidOperationException($"Do not specify both '{nameof(Authorized)}' and '{nameof(ChildContent)}'.");
        }

        if (NotAuthorized != null && AuthorizationFailed != null)
        {
            throw new InvalidOperationException($"Do not specify both '{nameof(NotAuthorized)}' and '{nameof(AuthorizationFailed)}'.");
        }

        if (AuthenticationState == null)
        {
            throw new InvalidOperationException($"Authorization requires a cascading parameter of type Task<{nameof(AuthenticationState)}>. Consider using {typeof(CascadingAuthenticationState).Name} to supply this.");
        }

        // Newer parameters arriving need to cancel the evaluation in flight so that it does not apply superseded results.
        authorizationCts?.Cancel();
        var cts = new CancellationTokenSource();
        authorizationCts = cts;
        var cancellationToken = cts.Token;

        // Clear the previous result of authorization
        // This will cause the Authorizing state to be displayed until the authorization has been completed
        currentAuthorizationResult = null;

        // Nothing in the authorization pipeline accepts a CancellationToken, so we cannot use it to abort the work.
        var authenticationState = await AuthenticationState;
        var authorizationResult = await AuthorizeAsync(authenticationState.User);

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        currentAuthenticationState = authenticationState;
        currentAuthorizationResult = authorizationResult;
    }

    /// <summary>
    /// Gets the data required to apply authorization rules.
    /// </summary>
    protected abstract IAuthorizeData[]? GetAuthorizeData();

    internal virtual object[]? GetAuthorizationMetadata() => GetAuthorizeData();

    private async Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user)
    {
        var metadata = GetAuthorizationMetadata();
        if (metadata is null || metadata.Length == 0)
        {
            // No authorization applies, so no need to consult the authorization service
            return AuthorizationResult.Success();
        }

        EnsureNoAuthenticationSchemeSpecified(metadata);

        var policy = await AuthorizationPolicy.CombineAsync(
            AuthorizationPolicyProvider, metadata);
        if (policy is null)
        {
            // The metadata contained nothing that contributes to a policy.
            return AuthorizationResult.Success();
        }

        return await AuthorizationService.AuthorizeAsync(user, Resource, policy);
    }

    private static void EnsureNoAuthenticationSchemeSpecified(object[] metadata)
    {
        // It's not meaningful to specify a nonempty scheme, since by the time Components
        // authorization runs, we already have a specific ClaimsPrincipal (we're stateful).
        // To avoid any confusion, ensure the developer isn't trying to specify a scheme.
        for (var i = 0; i < metadata.Length; i++)
        {
            if (metadata[i] is IAuthorizeData entry && !string.IsNullOrEmpty(entry.AuthenticationSchemes))
            {
                throw new NotSupportedException($"The authorization data specifies an authentication scheme with value '{entry.AuthenticationSchemes}'. Authentication schemes cannot be specified for components.");
            }
        }
    }
}
