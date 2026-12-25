// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using TestHelper;

namespace Microsoft.AspNetCore.Components.Analyzers.Test;

public class StateHasChangedAnalyzerTest : DiagnosticVerifier
{
    protected override DiagnosticAnalyzer GetCSharpDiagnosticAnalyzer() => new StateHasChangedAnalyzer();

    private static readonly string ComponentDeclarations = @"
    namespace Microsoft.AspNetCore.Components
    {
        using System;
        using System.Threading.Tasks;

        public struct ParameterView
        {
        }

        public sealed class ParameterAttribute : Attribute
        {
            public bool CaptureUnmatchedValues { get; set; }
        }

        public sealed class CascadingParameterAttribute : Attribute
        {
        }

        public interface IComponent { }

        public struct EventCallback
        {
            public EventCallback(Func<Task> callback) { }
        }

        public sealed class EventCallbackFactory
        {
            public EventCallback Create(object receiver, Action callback) => default;

            public EventCallback Create(object receiver, Func<Task> callback) => default;

            public EventCallback Create<T>(object receiver, Action<T> callback) => default;
        }

        public abstract class ComponentBase : IComponent
        {
            public EventCallbackFactory EventCallbackFactory => default;

            protected virtual void OnInitialized() { }

            protected virtual Task OnInitializedAsync() => Task.CompletedTask;

            protected virtual void OnParametersSet() { }

            protected virtual Task OnParametersSetAsync() => Task.CompletedTask;

            public virtual Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;

            protected Task InvokeAsync(Action workItem) => Task.CompletedTask;

            protected void StateHasChanged() { }
        }
    }
";

    [Fact]
    public void OnLifecycleEvents_WithStateHasChanged_ReportsDiagnostic()
    {

        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            protected override void OnInitialized()
            {
                StateHasChanged();
            }

            protected override void OnParametersSet()
            {
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitialized' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 10, 17) }
            },
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnParametersSet' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 15, 17) }
            });
    }

    [Fact]
    public void OnAsyncLifecycleEvents_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            private int _refreshCount;

            protected override async Task OnInitializedAsync()
            {
                _refreshCount++;
                StateHasChanged();

                await Task.Delay(1);

                _refreshCount++;
                StateHasChanged();

                await Task.Delay(1);

                _refreshCount++;
                StateHasChanged();
            }

            protected override async Task OnParametersSetAsync()
            {
                _refreshCount++;
                StateHasChanged();

                await Task.Delay(1);

                _refreshCount++;
                StateHasChanged();

                await Task.Delay(1);

                _refreshCount++;
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 14, 17) }
            },
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 24, 17) }
            },
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnParametersSetAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 30, 17) }
            },
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnParametersSetAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 40, 17) }
            });
    }

    [Fact]
    public void EventHandler_ReportsRedundantStateHasChangedCalls()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            private int _refreshCount;

            public EventCallback OnRefresh => EventCallbackFactory.Create(this, OnRefreshClicked);

            private async Task OnRefreshClicked()
            {
                _refreshCount++;
                StateHasChanged();

                await Task.Delay(1);

                _refreshCount++;
                StateHasChanged();

                await Task.Delay(1);

                _refreshCount++;
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnRefreshClicked' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 16, 17) }
            },
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnRefreshClicked' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 26, 17) }
            });
    }

    [Fact]
    public void ExpressionBodyLifecycleMethod_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            protected override void OnInitialized() => StateHasChanged();

            protected override void OnParametersSet() => StateHasChanged();
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitialized' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 8, 56) }
            },
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnParametersSet' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 10, 58) }
            });
    }

    [Fact]
    public void SyncEventHandlerAction_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            public EventCallback OnRefresh => EventCallbackFactory.Create(this, OnRefreshClicked);

            private void OnRefreshClicked()
            {
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnRefreshClicked' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 12, 17) }
            });
    }

    [Fact]
    public void SingleAwaitLifecycleMethod_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                StateHasChanged();

                await Task.Delay(1);
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 11, 17) }
            });
    }

    [Fact]
    public void SingleAwaitEventHandler_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            public EventCallback OnRefresh => EventCallbackFactory.Create(this, OnRefreshClicked);

            private async Task OnRefreshClicked()
            {
                StateHasChanged();

                await Task.Delay(1);
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnRefreshClicked' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 13, 17) }
            });
    }

    [Fact]
    public void ExpressionBodiedEventHandler_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            public EventCallback OnRefresh => EventCallbackFactory.Create(this, OnRefreshClicked);

            private void OnRefreshClicked() => StateHasChanged();
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnRefreshClicked' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 10, 48) }
            });
    }

    [Fact]
    public void MultiLevelInheritance_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class MyBase : ComponentBase
        {
        }

        class TestComponent : MyBase
        {
            protected override void OnInitialized()
            {
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitialized' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 14, 17) }
            });
    }

    [Fact]
    public void ExplicitThisQualifier_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            protected override void OnInitialized()
            {
                this.StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitialized' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 10, 17) }
            });
    }

    [Fact]
    public void SyncEventHandlerActionOfT_WithStateHasChanged_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            public EventCallback OnCountChangedCallback => EventCallbackFactory.Create<int>(this, OnCountChanged);

            private void OnCountChanged(int value)
            {
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnCountChanged' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 12, 17) }
            });
    }

    [Fact]
    public void StateHasChangedBetweenTwoAwaits_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await Task.Delay(1);

                StateHasChanged();

                await Task.Delay(1);
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void StateHasChangedInsideAwaitForeach_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await foreach (var item in StreamAsync())
                {
                    StateHasChanged();
                }
            }

            private static async IAsyncEnumerable<int> StreamAsync()
            {
                await Task.Delay(1);
                yield return 1;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void StateHasChangedBeforeAwaitForeach_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                StateHasChanged();

                await foreach (var item in StreamAsync())
                {
                }
            }

            private static async IAsyncEnumerable<int> StreamAsync()
            {
                await Task.Delay(1);
                yield return 1;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 12, 17) }
            });
    }

    [Fact]
    public void StateHasChangedAfterAwaitForeach_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await foreach (var item in StreamAsync())
                {
                }

                StateHasChanged();
            }

            private static async IAsyncEnumerable<int> StreamAsync()
            {
                await Task.Delay(1);
                yield return 1;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 16, 17) }
            });
    }

    [Fact]
    public void StateHasChangedInsideAwaitUsingBlock_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await using (var scope = new Scope())
                {
                    StateHasChanged();
                }
            }

            private sealed class Scope : IAsyncDisposable
            {
                public ValueTask DisposeAsync() => default;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 14, 21) }
            });
    }

    [Fact]
    public void StateHasChangedInsideAwaitUsingBlockAfterAwait_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await Task.Delay(1);

                await using (var scope = new Scope())
                {
                    StateHasChanged();
                }
            }

            private sealed class Scope : IAsyncDisposable
            {
                public ValueTask DisposeAsync() => default;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void StateHasChangedAfterAwaitUsingDeclaration_ReportsDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await using var scope = new Scope();

                StateHasChanged();
            }

            private sealed class Scope : IAsyncDisposable
            {
                public ValueTask DisposeAsync() => default;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 14, 17) }
            });
    }

    [Fact]
    public void StateHasChangedBetweenAwaitAndUsingDeclarationDisposal_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await using var scope = new Scope();

                await Task.Delay(1);

                StateHasChanged();
            }

            private sealed class Scope : IAsyncDisposable
            {
                public ValueTask DisposeAsync() => default;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void NonComponentBaseClassWithOnInitialized_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        class TestComponent
        {
            protected void OnInitialized()
            {
                StateHasChanged();
            }

            protected void StateHasChanged()
            {
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void StateHasChangedInsideNestedFunctionLike_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            protected override void OnInitialized()
            {
                void Refresh() => StateHasChanged();
                System.Action refresh = () => StateHasChanged();

                Refresh();
                refresh();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void StateHasChangedInInvokeAsyncLambda_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Threading.Tasks;

        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
                await InvokeAsync(() => StateHasChanged());
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void PrivateMethodThatIsNotEventHandler_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            private void Refresh()
            {
                StateHasChanged();
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void SetParametersAsync_WithStateHasChanged_DoesNotReportDiagnostic()
    {
        var test = @"
    namespace ConsoleApplication1
    {
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Components;

        class TestComponent : ComponentBase
        {
            public override Task SetParametersAsync(ParameterView parameters)
            {
                StateHasChanged();

                return Task.CompletedTask;
            }
        }
    }" + ComponentDeclarations;

        VerifyCSharpDiagnostic(test);
    }

    private static string WrapInEventHandler(string body) => @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Threading.Tasks;
        class TestComponent : ComponentBase
        {
            public EventCallback OnRefresh => EventCallbackFactory.Create(this, Refresh);

            private async Task Refresh()
            {
" + body + @"
            }
        }
    }" + ComponentDeclarations;

    [Theory]
    [InlineData("while (true) { await Task.Delay(1); StateHasChanged(); }")]
    [InlineData("while (true) { StateHasChanged(); await Task.Delay(1); }")]
    [InlineData("for (var i = 0; i < 3; i++) { await Task.Delay(1); StateHasChanged(); }")]
    [InlineData("foreach (var i in new[] { 1, 2 }) { StateHasChanged(); await Task.Delay(1); }")]
    public void StateHasChangedInLoopThatAwaitsInEventHandler_DoesNotReportDiagnostic(string body)
    {
        var test = WrapInEventHandler(body);

        VerifyCSharpDiagnostic(test);
    }

    [Fact]
    public void StateHasChangedInInitializerOfLoopThatAwaitsInEventHandler_ReportsDiagnostic()
    {
        var body = "var busy = true; for (StateHasChanged(); busy; ) { await Task.Delay(1); }";
        var test = WrapInEventHandler(body);

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'Refresh' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 12, body.IndexOf("StateHasChanged();", StringComparison.Ordinal) + 1) }
            });
    }

    [Fact]
    public void StateHasChangedInDeeplyNestedLoopsThatAwait_DoesNotReportDiagnostic()
    {
        var body = "await Task.Delay(1); StateHasChanged();";
        for (var depth = 0; depth < 40; depth++)
        {
            body = "while (true) { " + body + " }";
        }

        var test = WrapInOnInitializedAsync(body);

        VerifyCSharpDiagnostic(test);
    }

    private static string WrapInOnInitializedAsync(string body) => @"
    namespace ConsoleApplication1
    {
        using Microsoft.AspNetCore.Components;
        using System.Threading.Tasks;
        class TestComponent : ComponentBase
        {
            protected override async Task OnInitializedAsync()
            {
" + body + @"
            }
            private static bool Random() => true;
            private sealed class D : System.IAsyncDisposable
            {
                public ValueTask DisposeAsync() => default;
            }
        }
    }" + ComponentDeclarations;

    [Theory]
    [InlineData("while (true) { await Task.Delay(1); StateHasChanged(); }")]
    [InlineData("while (true) { StateHasChanged(); await Task.Delay(1); }")]
    [InlineData("do { await Task.Delay(1); StateHasChanged(); } while (true);")]
    [InlineData("do { StateHasChanged(); await Task.Delay(1); } while (true);")]
    [InlineData("for (var i = 0; i < 3; i++) { await Task.Delay(1); StateHasChanged(); }")]
    [InlineData("for (var i = 0; i < 3; i++) { StateHasChanged(); await Task.Delay(1); }")]
    [InlineData("foreach (var i in new[] { 1, 2 }) { await Task.Delay(1); StateHasChanged(); }")]
    [InlineData("foreach (var i in new[] { 1, 2 }) { StateHasChanged(); await Task.Delay(1); }")]
    [InlineData("while (true) { if (Random()) { await Task.Delay(1); } StateHasChanged(); }")]
    [InlineData("while (true) { StateHasChanged(); if (Random()) { await Task.Delay(1); } }")]
    [InlineData("while (await Task.FromResult(true)) { StateHasChanged(); }")]
    [InlineData("do { StateHasChanged(); } while (await Task.FromResult(true));")]
    [InlineData("for (var i = 0; await Task.FromResult(i < 3); i++) { StateHasChanged(); }")]
    [InlineData("for (var i = 0; i < 3; i += await Task.FromResult(1)) { StateHasChanged(); }")]
    [InlineData("while (true) { await Task.Delay(1); await Task.Delay(1); StateHasChanged(); }")]
    [InlineData("while (true) { for (var i = 0; i < 3; i++) { StateHasChanged(); } await Task.Delay(1); }")]
    [InlineData("while (true) { for (var i = 0; i < 3; i++) { await Task.Delay(1); } StateHasChanged(); }")]
    [InlineData("while (true) { for (var i = 0; i < 3; i++) { await Task.Delay(1); StateHasChanged(); } }")]
    [InlineData("while (true) { await using var d = new D(); StateHasChanged(); }")]
    public void StateHasChangedInLoopThatAwaits_DoesNotReportDiagnostic(string body)
    {
        var test = WrapInOnInitializedAsync(body);

        VerifyCSharpDiagnostic(test);
    }

    [Theory]
    [InlineData("StateHasChanged(); while (true) { await Task.Delay(1); }")]
    [InlineData("while (true) { await Task.Delay(1); } StateHasChanged();")]
    [InlineData("while (true) { await Task.Delay(1); }StateHasChanged();")]
    [InlineData("do { await Task.Delay(1); } while (true); StateHasChanged();")]
    [InlineData("do { await Task.Delay(1); } while (true);StateHasChanged();")]
    [InlineData("for (var i = 0; i < 3; i++) { await Task.Delay(1); } StateHasChanged();")]
    [InlineData("for (var i = 0; i < 3; i++) { await Task.Delay(1); }StateHasChanged();")]
    [InlineData("foreach (var i in new[] { 1, 2 }) { await Task.Delay(1); } StateHasChanged();")]
    [InlineData("foreach (var i in new[] { 1, 2 }) { await Task.Delay(1); }StateHasChanged();")]
    [InlineData("while (true) { await Task.Delay(1); } StateHasChanged(); while (true) { }")]
    [InlineData("while (true) { StateHasChanged(); } await Task.Delay(1);")]
    [InlineData("foreach (var i in new[] { 1, 2 }) { StateHasChanged(); }")]
    [InlineData("for (var i = 0; i < 3; i++) { StateHasChanged(); }")]
    [InlineData("while (true) { StateHasChanged(); break; }")]
    [InlineData("do { StateHasChanged(); } while (false);")]
    [InlineData("await Task.Delay(1); while (true) { StateHasChanged(); break; }")]
    [InlineData("for (var i = await Task.FromResult(0); i < 3; i++) { StateHasChanged(); }")]
    [InlineData("foreach (var i in await Task.FromResult(new[] { 1 })) { StateHasChanged(); }")]
    [InlineData("while (true) { System.Func<Task> f = async () => await Task.Delay(1); StateHasChanged(); break; }")]
    [InlineData("while (true) { async Task Local() => await Task.Delay(1); StateHasChanged(); break; }")]
    [InlineData("var busy = true; for (StateHasChanged(); busy; ) { await Task.Delay(1); }")]
    public void StateHasChangedOutsideAsynchronousLoopRegion_ReportsDiagnostic(string body)
    {
        var test = WrapInOnInitializedAsync(body);

        VerifyCSharpDiagnostic(
            test,
            new DiagnosticResult
            {
                Id = DiagnosticDescriptors.UnnecessaryStateHasChangedCall.Id,
                Message = "StateHasChanged is unnecessary in method 'OnInitializedAsync' and can be removed.",
                Severity = DiagnosticSeverity.Warning,
                Locations = new[] { new DiagnosticResultLocation("Test0.cs", 10, body.IndexOf("StateHasChanged();", StringComparison.Ordinal) + 1) }
            });
    }
}
