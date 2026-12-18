// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;

// The configurations of the test matrix. The build generates what CI runs from them: see E2EConfigurationAttribute and
// the README. Per-test times are from CI on Windows Helix machines (the run time of a configuration's tests over its
// tests), for splitting the long configurations into Helix work items, running the longest first, and balancing the
// shards of build agents.
//
// Server-Global-NoPrerender runs every test: Server tests are cheap, and it keeps the Selenium suite's coverage of
// Server without prerendering, which the default configurations don't have. (WebAssembly without prerendering is
// covered by StandaloneWebAssembly.)
//
// WebAssembly runs in StandaloneWebAssembly by default. WebAssembly-Global-Prerender runs only the tests that depend on
// a dimension (ConfigurationDimensions.WebAssemblyHosting or an option of the Blazor Web App): WebAssembly tests are
// expensive, and running every renderer-level test in it found no failure that the other configurations didn't find.

[assembly: E2EConfiguration("Static", RenderMode = TestRenderMode.Static)]

[assembly: E2EConfiguration("Server-Global-Prerender", RenderMode = TestRenderMode.Server, Interactivity = InteractivityLocation.Global, Prerender = true, EstimatedSecondsPerTest = 0.4)]
[assembly: E2EConfiguration("Server-Global-NoPrerender", RenderMode = TestRenderMode.Server, Interactivity = InteractivityLocation.Global, Prerender = false, RunsAllTests = true, EstimatedSecondsPerTest = 0.4)]
[assembly: E2EConfiguration("Server-PerPage-Prerender", RenderMode = TestRenderMode.Server, Interactivity = InteractivityLocation.PerPage, Prerender = true, EstimatedSecondsPerTest = 0.8)]
[assembly: E2EConfiguration("Server-PerPage-NoPrerender", RenderMode = TestRenderMode.Server, Interactivity = InteractivityLocation.PerPage, Prerender = false, EstimatedSecondsPerTest = 0.8)]

[assembly: E2EConfiguration("WebAssembly-Global-Prerender", RenderMode = TestRenderMode.WebAssembly, Interactivity = InteractivityLocation.Global, Prerender = true, EstimatedSecondsPerTest = 1.4)]
[assembly: E2EConfiguration("WebAssembly-Global-NoPrerender", RenderMode = TestRenderMode.WebAssembly, Interactivity = InteractivityLocation.Global, Prerender = false, EstimatedSecondsPerTest = 1.4)]
[assembly: E2EConfiguration("WebAssembly-PerPage-Prerender", RenderMode = TestRenderMode.WebAssembly, Interactivity = InteractivityLocation.PerPage, Prerender = true, EstimatedSecondsPerTest = 1.7)]
[assembly: E2EConfiguration("WebAssembly-PerPage-NoPrerender", RenderMode = TestRenderMode.WebAssembly, Interactivity = InteractivityLocation.PerPage, Prerender = false, EstimatedSecondsPerTest = 1.7)]

[assembly: E2EConfiguration("Auto-FirstVisit-Global-Prerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.FirstVisit, Interactivity = InteractivityLocation.Global, Prerender = true, EstimatedSecondsPerTest = 0.9)]
[assembly: E2EConfiguration("Auto-FirstVisit-Global-NoPrerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.FirstVisit, Interactivity = InteractivityLocation.Global, Prerender = false, EstimatedSecondsPerTest = 0.3)]
[assembly: E2EConfiguration("Auto-FirstVisit-PerPage-Prerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.FirstVisit, Interactivity = InteractivityLocation.PerPage, Prerender = true, EstimatedSecondsPerTest = 1.2)]
[assembly: E2EConfiguration("Auto-FirstVisit-PerPage-NoPrerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.FirstVisit, Interactivity = InteractivityLocation.PerPage, Prerender = false, EstimatedSecondsPerTest = 0.3)]
[assembly: E2EConfiguration("Auto-ReturningVisit-Global-Prerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.ReturningVisit, Interactivity = InteractivityLocation.Global, Prerender = true, EstimatedSecondsPerTest = 1.7)]
[assembly: E2EConfiguration("Auto-ReturningVisit-Global-NoPrerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.ReturningVisit, Interactivity = InteractivityLocation.Global, Prerender = false, EstimatedSecondsPerTest = 2.3)]
[assembly: E2EConfiguration("Auto-ReturningVisit-PerPage-Prerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.ReturningVisit, Interactivity = InteractivityLocation.PerPage, Prerender = true, EstimatedSecondsPerTest = 2.3)]
[assembly: E2EConfiguration("Auto-ReturningVisit-PerPage-NoPrerender", RenderMode = TestRenderMode.Auto, AutoVisit = AutoRenderModeVisit.ReturningVisit, Interactivity = InteractivityLocation.PerPage, Prerender = false, EstimatedSecondsPerTest = 2.3)]

[assembly: E2EConfiguration("StandaloneWebAssembly", HostingModel = HostingModel.StandaloneWebAssembly, EstimatedSecondsPerTest = 1.2)]
[assembly: E2EConfiguration("WebView", HostingModel = HostingModel.WebView, EstimatedSecondsPerTest = 0.25)]
