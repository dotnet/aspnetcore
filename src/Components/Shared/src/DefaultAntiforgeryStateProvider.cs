// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Forms;

internal class DefaultAntiforgeryStateProvider : AntiforgeryStateProvider
{
    protected AntiforgeryRequestToken? _currentToken;

    [PersistentState]
    public AntiforgeryRequestToken? CurrentToken
    {
        get => _currentToken ??= GetAntiforgeryTokenForPersistence();
        set => _currentToken = value;
    }

    /// <inheritdoc />
    public override AntiforgeryRequestToken? GetAntiforgeryToken() => _currentToken;

    protected virtual AntiforgeryRequestToken? GetAntiforgeryTokenForPersistence() => GetAntiforgeryToken();
}
