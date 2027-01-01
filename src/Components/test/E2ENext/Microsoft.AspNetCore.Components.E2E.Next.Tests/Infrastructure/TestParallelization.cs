// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

// Each test process runs three tests at a time. The tests spend much of their time waiting for the browser and the app,
// so with CPU limits like CI's 4 vCPUs, three at a time ran the suite in about 60% of the sequential time; four weren't
// faster. Tests with the same app options share the app, so scenarios keep per-test state out of static fields (see the
// README). A test that can't run next to others has [DoNotParallelize].
[assembly: Parallelize(Workers = 3, Scope = ExecutionScope.MethodLevel)]
