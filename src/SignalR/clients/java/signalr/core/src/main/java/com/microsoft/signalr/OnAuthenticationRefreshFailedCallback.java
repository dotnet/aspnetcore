// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

package com.microsoft.signalr;

/**
 * A callback to register with {@link HubConnection#onAuthenticationRefreshFailed(OnAuthenticationRefreshFailedCallback)}.
 */
public interface OnAuthenticationRefreshFailedCallback {
    /**
     * Invoked after an attempt to refresh authentication has failed.
     *
     * @param error The error that caused the refresh to fail.
     */
    void invoke(Throwable error);
}
