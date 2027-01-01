// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

package com.microsoft.signalr;

/**
 * A callback to register with {@link HubConnection#onAuthenticationRefreshed(OnAuthenticationRefreshedCallback)}.
 */
public interface OnAuthenticationRefreshedCallback {
    /**
     * Invoked after authentication has been refreshed.
     *
     * @param tokenLifetimeInSeconds The new token lifetime reported by the server, in seconds, or null if the server didn't report one.
     */
    void invoke(Long tokenLifetimeInSeconds);
}
