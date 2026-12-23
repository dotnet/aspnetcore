// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Rewrite.Logging;
using Microsoft.AspNetCore.Rewrite.UrlActions;

namespace Microsoft.AspNetCore.Rewrite.ApacheModRewrite;

internal sealed class ApacheModRewriteRule : IRule
{
    public UrlMatch InitialMatch { get; }
    public IList<Condition>? Conditions { get; }
    public IList<UrlAction> Actions { get; }

    // With the [B] flag the action escapes the whole substitution itself, so the path is not escaped again.
    private readonly bool _escapesBackReferences;

    public ApacheModRewriteRule(UrlMatch initialMatch, IList<Condition>? conditions, IList<UrlAction> urlActions)
    {
        Conditions = conditions;
        InitialMatch = initialMatch;
        Actions = urlActions;
        _escapesBackReferences = urlActions.Any(a => a is RewriteAction { EscapeBackReferences: true } or RedirectAction { EscapeBackReferences: true });
    }

    public void ApplyRule(RewriteContext context)
    {
        // 1. Figure out which section of the string to match for the initial rule.
        var path = context.HttpContext.Request.Path;
        var initMatchRes = InitialMatch.Evaluate(_escapesBackReferences ? path.ToString() : UrlNormalizer.EscapePath(path), context);

        if (!initMatchRes.Success)
        {
            context.Logger.ModRewriteNotMatchedRule();
            return;
        }

        BackReferenceCollection? condBackReferences = null;
        if (Conditions != null)
        {
            var condResult = ConditionEvaluator.Evaluate(Conditions, context, initMatchRes.BackReferences);
            if (!condResult.Success)
            {
                context.Logger.ModRewriteNotMatchedRule();
                return;
            }

            condBackReferences = condResult.BackReferences;
        }

        // At this point, we know our rule passed, first apply pre conditions,
        // which can modify things like the cookie or env, and then apply the action
        context.Logger.ModRewriteMatchedRule();

        foreach (var action in Actions)
        {
            action.ApplyAction(context, initMatchRes?.BackReferences, condBackReferences);
        }
    }
}
