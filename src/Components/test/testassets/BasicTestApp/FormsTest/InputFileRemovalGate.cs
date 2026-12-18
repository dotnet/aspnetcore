// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading.Tasks;

namespace BasicTestApp.FormsTest;

public sealed class InputFileRemovalGate
{
    public Func<Task> RemoveAsync { get; set; }
}
