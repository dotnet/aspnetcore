// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

package com.microsoft.signalr;

import java.io.IOException;

import com.google.gson.stream.JsonReader;
import com.google.gson.stream.JsonToken;

class AuthenticationRefreshResponse {
    private String accessToken;
    private Long tokenLifetimeInSeconds;

    public AuthenticationRefreshResponse(JsonReader reader) {
        try {
            reader.beginObject();
            // Both properties are optional, so an empty object is a valid response.
            while (reader.hasNext()) {
                String name = reader.nextName();
                if (name.equals("accessToken") && reader.peek() == JsonToken.STRING) {
                    this.accessToken = reader.nextString();
                } else if (name.equals("tokenLifetimeSeconds")) {
                    this.tokenLifetimeInSeconds = readTokenLifetime(reader);
                } else {
                    reader.skipValue();
                }
            }
            reader.endObject();
            reader.close();
        } catch (IOException ex) {
            throw new RuntimeException("Error reading AuthenticationRefreshResponse", ex);
        }
    }

    // Returns null when the server didn't provide a usable lifetime.
    static Long readTokenLifetime(JsonReader reader) throws IOException {
        if (reader.peek() != JsonToken.NUMBER) {
            reader.skipValue();
            return null;
        }

        long tokenLifetime = (long) Math.min(reader.nextDouble(), Integer.MAX_VALUE);
        return tokenLifetime > 0 ? tokenLifetime : null;
    }

    public String getAccessToken() {
        return accessToken;
    }

    public Long getTokenLifetimeInSeconds() {
        return tokenLifetimeInSeconds;
    }
}
