// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;

internal interface IRequestBodyDataRateLimiter
{
    void Tick(TimeSpan elapsed);

    IReadOnlyList<long> CollectTimedOutStreamIds();

    void StartRequestBody(HttpProtocol context, MinDataRate minRate);
    void StopRequestBody(HttpProtocol context);
    void StartTimingRead(HttpProtocol context);
    void StopTimingRead(HttpProtocol context);
    void BytesRead(HttpProtocol context, long count);
}
