// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

package com.microsoft.signalr;

import static org.junit.jupiter.api.Assertions.*;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicReference;

import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

import io.reactivex.rxjava3.core.Completable;
import io.reactivex.rxjava3.core.Single;
import io.reactivex.rxjava3.plugins.RxJavaPlugins;
import io.reactivex.rxjava3.subjects.CompletableSubject;
import io.reactivex.rxjava3.subjects.SingleSubject;

@ExtendWith({RxJavaUnhandledExceptionsExtensions.class})
class AuthenticationRefreshTest {
    private static final String NEGOTIATE_URL = "http://example.com/negotiate?negotiateVersion=1";
    private static final String REFRESH_URL = "http://example.com/refresh";
    private static final String RECORD_SEPARATOR = "\u001e";

    private static Single<HttpResponse> json(String content) {
        return Single.just(new HttpResponse(200, "", TestUtils.stringToByteBuffer(content)));
    }

    private static String negotiateContent(String transport, String extraProperties) {
        return "{\"connectionId\":\"connection-id\",\"connectionToken\":\"connection-token\",\"negotiateVersion\":1," + extraProperties
            + "\"availableTransports\":[{\"transport\":\"" + transport + "\",\"transferFormats\":[\"Text\",\"Binary\"]}]}";
    }

    private static TestHttpClient createClient(String extraNegotiateProperties) {
        return new TestHttpClient().on("POST", NEGOTIATE_URL, req -> json(negotiateContent("WebSockets", extraNegotiateProperties)));
    }

    private static HttpHubConnectionBuilder createBuilder(TestHttpClient client) {
        AtomicInteger tokenCount = new AtomicInteger();
        return HubConnectionBuilder.create("http://example.com")
            .withTransportImplementation(new MockTransport())
            .withHttpClient(client)
            .withAccessTokenProvider(Single.fromCallable(() -> "token" + tokenCount.incrementAndGet()));
    }

    private static void await(Completable completable) {
        completable.timeout(30, TimeUnit.SECONDS).blockingAwait();
    }

    @ParameterizedTest
    @CsvSource({
        "http://example.com/hub,http://example.com/hub/refresh",
        "http://example.com/hub/,http://example.com/hub/refresh",
        "http://example.com/hub?q=my/Data,http://example.com/hub/refresh?q=my/Data"})
    public void refreshUrlKeepsQueryString(String url, String expected) {
        assertEquals(expected, Negotiate.resolveRefreshUrl(url));
    }

    @Test
    public void refreshSendsNewTokenAndConnectionToken() {
        AtomicReference<HttpRequest> request = new AtomicReference<>();
        TestHttpClient client = createClient("").on("POST", REFRESH_URL, req -> {
            request.set(req);
            return json("{\"tokenLifetimeSeconds\":3600}");
        });
        List<Long> lifetimes = new ArrayList<>();

        try (HubConnection hubConnection = createBuilder(client).withHeader("custom", "value").build()) {
            hubConnection.onAuthenticationRefreshed(lifetime -> {
                throw new RuntimeException("Errors from callbacks are ignored");
            });
            hubConnection.onAuthenticationRefreshed(lifetimes::add);
            await(hubConnection.start());
            await(hubConnection.refreshAuthentication());

            assertEquals("Bearer token2", request.get().getHeaders().get("Authorization"));
            assertEquals("connection-token", request.get().getHeaders().get("X-SignalR-Connection-Token"));
            assertEquals("value", request.get().getHeaders().get("custom"));
            assertEquals(Collections.singletonList(3600L), lifetimes);
            assertEquals(HubConnectionState.CONNECTED, hubConnection.getConnectionState());
        }
    }

    @ParameterizedTest
    @CsvSource(delimiter = ';', value = {
        "{}",
        "{\"tokenLifetimeSeconds\":null,\"accessToken\":null}",
        "{\"tokenLifetimeSeconds\":0,\"extra\":[1]}"})
    public void refreshWithoutTokenLifetimeSucceeds(String content) {
        TestHttpClient client = createClient("").on("POST", REFRESH_URL, req -> json(content));
        List<Long> lifetimes = new ArrayList<>();

        try (HubConnection hubConnection = createBuilder(client).build()) {
            hubConnection.onAuthenticationRefreshed(lifetimes::add);
            await(hubConnection.start());
            await(hubConnection.refreshAuthentication());
            assertEquals(Collections.singletonList((Long) null), lifetimes);
        }
    }

    @Test
    public void failedRefreshReportsErrorAndKeepsConnection() {
        TestHttpClient client = createClient("").on("POST", REFRESH_URL, req -> Single.just(new HttpResponse(403, "Forbidden")));
        AtomicReference<Throwable> callbackError = new AtomicReference<>();

        try (HubConnection hubConnection = createBuilder(client).build()) {
            hubConnection.onAuthenticationRefreshFailed(callbackError::set);
            await(hubConnection.start());

            HttpRequestException error = assertThrows(HttpRequestException.class, () -> await(hubConnection.refreshAuthentication()));
            assertEquals(403, error.getStatusCode());
            assertSame(error, callbackError.get());
            assertEquals(HubConnectionState.CONNECTED, hubConnection.getConnectionState());
        }
    }

    @Test
    public void accessTokenProviderErrorFailsRefresh() {
        TestHttpClient client = createClient("");
        AtomicInteger tokenCount = new AtomicInteger();
        AtomicReference<Throwable> callbackError = new AtomicReference<>();

        try (HubConnection hubConnection = createBuilder(client).withAccessTokenProvider(Single.defer(() ->
                tokenCount.getAndIncrement() == 0 ? Single.just("token") : Single.error(new RuntimeException("No token")))).build()) {
            hubConnection.onAuthenticationRefreshFailed(callbackError::set);
            await(hubConnection.start());

            RuntimeException error = assertThrows(RuntimeException.class, () -> await(hubConnection.refreshAuthentication()));
            assertEquals("No token", error.getMessage());
            assertSame(error, callbackError.get());
            // Only negotiate
            assertEquals(1, client.getSentRequests().size());
        }
    }

    @Test
    public void refreshThrowsWhenNotConnected() {
        HubConnection hubConnection = createBuilder(createClient("")).build();
        RuntimeException error = assertThrows(RuntimeException.class, () -> hubConnection.refreshAuthentication());
        assertEquals("The 'refreshAuthentication' method cannot be called if the connection is not active.", error.getMessage());
    }

    @Test
    public void refreshThrowsWhenNegotiationIsSkipped() {
        try (HubConnection hubConnection = TestUtils.createHubConnection("http://example.com")) {
            await(hubConnection.start());
            RuntimeException error = assertThrows(RuntimeException.class, () -> hubConnection.refreshAuthentication());
            assertEquals("The 'refreshAuthentication' method cannot be called if the connection skipped negotiation.", error.getMessage());
        }
    }

    @Test
    public void automaticRefreshRepeatsWithNewLifetime() throws InterruptedException {
        CountDownLatch refreshes = new CountDownLatch(2);
        TestHttpClient client = createClient("\"tokenLifetimeSeconds\":1,").on("POST", REFRESH_URL, req -> json("{\"tokenLifetimeSeconds\":1}"));

        try (HubConnection hubConnection = createBuilder(client).withAuthenticationRefresh().build()) {
            hubConnection.onAuthenticationRefreshed(lifetime -> refreshes.countDown());
            await(hubConnection.start());
            assertTrue(refreshes.await(30, TimeUnit.SECONDS));
        }
    }

    @Test
    public void automaticRefreshWaitsForAtLeastHalfOfLifetime() throws InterruptedException {
        AtomicInteger refreshes = new AtomicInteger();
        TestHttpClient client = createClient("\"tokenLifetimeSeconds\":3600,").on("POST", REFRESH_URL, req -> {
            refreshes.incrementAndGet();
            return json("{}");
        });

        // The lead time is longer than the lifetime, which must not cause an immediate refresh.
        try (HubConnection hubConnection = createBuilder(client).withAuthenticationRefresh(Long.MAX_VALUE).build()) {
            await(hubConnection.start());
            Thread.sleep(500);
            assertEquals(0, refreshes.get());
        }
    }

    @Test
    public void automaticRefreshIsOptIn() throws InterruptedException {
        TestHttpClient client = createClient("\"tokenLifetimeSeconds\":1,").on("POST", REFRESH_URL, req -> json("{}"));

        try (HubConnection hubConnection = createBuilder(client).build()) {
            await(hubConnection.start());
            Thread.sleep(1200);
            assertEquals(1, client.getSentRequests().size());
        }
    }

    @Test
    public void stoppingCancelsAutomaticRefresh() throws InterruptedException {
        TestHttpClient client = createClient("\"tokenLifetimeSeconds\":1,").on("POST", REFRESH_URL, req -> json("{}"));
        HubConnection hubConnection = createBuilder(client).withAuthenticationRefresh().build();

        await(hubConnection.start());
        await(hubConnection.stop());
        Thread.sleep(1200);
        assertEquals(1, client.getSentRequests().size());
    }

    @Test
    public void refreshThatCompletesAfterStopDoesNotScheduleAnother() throws InterruptedException {
        SingleSubject<HttpResponse> response = SingleSubject.create();
        TestHttpClient client = createClient("").on("POST", REFRESH_URL, req -> response);
        HubConnection hubConnection = createBuilder(client).withAuthenticationRefresh().build();

        await(hubConnection.start());
        Completable refresh = hubConnection.refreshAuthentication();
        await(hubConnection.stop());
        response.onSuccess(new HttpResponse(200, "", TestUtils.stringToByteBuffer("{\"tokenLifetimeSeconds\":1}")));
        await(refresh);

        Thread.sleep(1200);
        // Negotiate and one refresh
        assertEquals(2, client.getSentRequests().size());
    }

    @Test
    public void replacedTimerDoesNotRefreshOrClearItsReplacement() {
        TestHttpClient client = createClient("").on("POST", REFRESH_URL, req -> json("{\"tokenLifetimeSeconds\":3600}"));

        try (HubConnection hubConnection = createBuilder(client).withAuthenticationRefresh().build()) {
            await(hubConnection.start());

            Runnable replacedTimer = refreshAndCaptureTimer(hubConnection);
            Runnable currentTimer = refreshAndCaptureTimer(hubConnection);
            // Negotiate and two refreshes
            assertEquals(3, client.getSentRequests().size());

            // Same as a timer that was already waiting for the lock when it was disposed
            replacedTimer.run();
            assertEquals(3, client.getSentRequests().size());

            currentTimer.run();
            assertEquals(4, client.getSentRequests().size());
        }
    }

    private static Runnable refreshAndCaptureTimer(HubConnection hubConnection) {
        Thread testThread = Thread.currentThread();
        AtomicReference<Runnable> timer = new AtomicReference<>();
        RxJavaPlugins.setScheduleHandler(runnable -> {
            // The test client responds synchronously, so the timer is the first thing scheduled on this thread.
            if (Thread.currentThread() == testThread) {
                timer.compareAndSet(null, runnable);
            }
            return runnable;
        });
        try {
            // Already completed, no need for a timeout that would also be scheduled
            hubConnection.refreshAuthentication().blockingAwait();
        } finally {
            RxJavaPlugins.setScheduleHandler(null);
        }
        assertNotNull(timer.get());
        return timer.get();
    }

    @Test
    public void negativeLeadTimeThrows() {
        assertThrows(IllegalArgumentException.class, () -> HubConnectionBuilder.create("http://example.com").withAuthenticationRefresh(-1));
    }

    @Test
    public void refreshAfterRedirectUsesOriginalUrlAndUpdatesTransportToken() {
        AtomicReference<HttpRequest> refreshRequest = new AtomicReference<>();
        AtomicReference<String> pollToken = new AtomicReference<>();
        AtomicInteger polls = new AtomicInteger();
        CompletableSubject stopped = CompletableSubject.create();
        CompletableSubject polledWithNewToken = CompletableSubject.create();
        TestHttpClient client = new TestHttpClient()
            .on("GET", req -> {
                String token = req.getHeaders().get("Authorization");
                switch (polls.getAndIncrement()) {
                    case 0:
                        pollToken.set(token);
                        return Single.just(new HttpResponse(200));
                    case 1:
                        return json("{}" + RECORD_SEPARATOR);
                    default:
                        if ("Bearer service2".equals(token)) {
                            polledWithNewToken.onComplete();
                            return stopped.andThen(Single.just(new HttpResponse(204)));
                        }
                        return Single.just(new HttpResponse(200)).delay(10, TimeUnit.MILLISECONDS);
                }
            })
            .on("POST", req -> Single.just(new HttpResponse(200)))
            .on("POST", NEGOTIATE_URL, req -> json("{\"url\":\"http://service.com/\",\"accessToken\":\"service1\",\"tokenLifetimeSeconds\":3600}"))
            .on("POST", "http://service.com/negotiate?negotiateVersion=1", req -> json(negotiateContent("LongPolling", "")))
            .on("POST", REFRESH_URL, req -> {
                refreshRequest.set(req);
                return json("{\"accessToken\":\"service2\"}");
            })
            .on("DELETE", req -> {
                stopped.onComplete();
                return Single.just(new HttpResponse(200));
            });

        try (HubConnection hubConnection = createBuilder(client).withTransportImplementation(null).build()) {
            await(hubConnection.start());
            assertEquals("Bearer service1", pollToken.get());

            await(hubConnection.refreshAuthentication());
            assertEquals("Bearer token2", refreshRequest.get().getHeaders().get("Authorization"));
            assertEquals("connection-token", refreshRequest.get().getHeaders().get("X-SignalR-Connection-Token"));
            await(polledWithNewToken);
        }
    }

    @ParameterizedTest
    @CsvSource({"true", "false"})
    public void longPollingRefreshesWhenServerRequiresIt(boolean refreshSucceeds) {
        AtomicInteger polls = new AtomicInteger();
        AtomicInteger refreshes = new AtomicInteger();
        AtomicReference<String> closeError = new AtomicReference<>();
        CompletableSubject closed = CompletableSubject.create();
        TestHttpClient client = new TestHttpClient()
            .on("GET", req -> {
                switch (polls.getAndIncrement()) {
                    case 0:
                        return Single.just(new HttpResponse(200));
                    case 1:
                        return Single.just(new HttpResponse(409, "", TestUtils.stringToByteBuffer("{\"error\":\"authentication_refresh_required\"}")));
                    default:
                        return Single.just(new HttpResponse(204));
                }
            })
            .on("DELETE", req -> Single.just(new HttpResponse(200)));
        LongPollingTransport transport = new LongPollingTransport(new HashMap<>(), client, Single.just(""), Completable.defer(() -> {
            refreshes.incrementAndGet();
            return refreshSucceeds ? Completable.complete() : Completable.error(new RuntimeException("Refresh failed"));
        }));
        transport.setOnClose(error -> {
            closeError.set(error);
            closed.onComplete();
        });

        await(transport.start("http://example.com?id=connection-token"));
        await(closed);

        assertEquals(1, refreshes.get());
        assertEquals(refreshSucceeds ? 3 : 2, polls.get());
        assertEquals(refreshSucceeds ? null : "Refresh failed", closeError.get());
    }

    @Test
    public void longPollingCanStopWhileRefreshIsPending() {
        AtomicInteger polls = new AtomicInteger();
        AtomicInteger closes = new AtomicInteger();
        AtomicReference<String> closeError = new AtomicReference<>();
        CompletableSubject refreshStarted = CompletableSubject.create();
        CompletableSubject refresh = CompletableSubject.create();
        TestHttpClient client = new TestHttpClient()
            .on("GET", req -> polls.getAndIncrement() == 0
                ? Single.just(new HttpResponse(200))
                : Single.just(new HttpResponse(409, "", TestUtils.stringToByteBuffer("{\"error\":\"authentication_refresh_required\"}"))))
            .on("DELETE", req -> Single.just(new HttpResponse(200)));
        LongPollingTransport transport = new LongPollingTransport(new HashMap<>(), client, Single.just(""),
            refresh.doOnSubscribe(d -> refreshStarted.onComplete()));
        transport.setOnClose(error -> {
            closeError.set(error);
            closes.incrementAndGet();
        });

        await(transport.start("http://example.com?id=connection-token"));
        await(refreshStarted);
        await(transport.stop());

        // A late failure is ignored
        refresh.onError(new RuntimeException("Refresh failed"));
        assertEquals(2, polls.get());
        assertEquals(1, closes.get());
        assertNull(closeError.get());
    }

    @Test
    public void longPollingClosesWhenRefreshDoesNotHelp() {
        AtomicInteger polls = new AtomicInteger();
        AtomicInteger refreshes = new AtomicInteger();
        AtomicReference<String> closeError = new AtomicReference<>();
        CompletableSubject closed = CompletableSubject.create();
        TestHttpClient client = new TestHttpClient()
            .on("GET", req -> polls.getAndIncrement() == 0
                ? Single.just(new HttpResponse(200))
                : Single.just(new HttpResponse(409, "", TestUtils.stringToByteBuffer("{\"error\":\"authentication_refresh_required\"}"))))
            .on("DELETE", req -> Single.just(new HttpResponse(200)));
        LongPollingTransport transport = new LongPollingTransport(new HashMap<>(), client, Single.just(""),
            Completable.fromAction(refreshes::incrementAndGet));
        transport.setOnClose(error -> {
            closeError.set(error);
            closed.onComplete();
        });

        await(transport.start("http://example.com?id=connection-token"));
        await(closed);

        assertEquals(1, refreshes.get());
        assertEquals("Unexpected response code 409.", closeError.get());
    }
}
