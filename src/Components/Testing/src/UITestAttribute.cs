// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Marks a <c>partial</c> E2E UI test class for source generation. The bundled generator
/// emits the test-framework binding onto the annotated class — for MSTest that is
/// <c>[TestClass]</c> unless the class has it, a <c>TestContext</c> property unless the class
/// has one, and the <c>[TestInitialize]</c>/<c>[TestCleanup]</c> hooks that drive the
/// <see cref="UITest.InitializeCoreAsync"/> / <see cref="UITest.CleanupCoreAsync"/>
/// lifecycle and attach diagnostics.
/// </summary>
/// <remarks>
/// <para>
/// Apply to each non-abstract class with test methods that derives from <see cref="UITest"/>
/// (or one of its subclasses), and declare the class, and any class that contains it,
/// <c>partial</c>. The attribute isn't inherited, so mark each test class. A test class whose
/// base class already has the binding only gets <c>[TestClass]</c>. The build reports test
/// classes that aren't marked, or that the generator can't extend.
/// </para>
/// <para>
/// Using this attribute lets the test class stay free of any hand-written test-framework
/// wiring while the library itself takes no dependency on a specific test framework.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class UITestAttribute : Attribute
{
}
