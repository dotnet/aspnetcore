// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Text.Encodings.Web;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Mvc.TagHelpers.Cache;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Mvc.Microbenchmarks;

[MemoryDiagnoser]
public class CacheTagKeySerializationBenchmark
{
    private CacheTagHelper _cacheTagHelper;
    private DistributedCacheTagHelper _distributedCacheTagHelper;
    private TagHelperContext _tagHelperContext;

    [GlobalSetup]
    public void Setup()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = new QueryString("?category=books&page=2&sort=name");
        httpContext.Request.Headers.AcceptLanguage = "en-US,en;q=0.9";
        httpContext.Request.Headers.Cookie = "theme=dark";
        var viewContext = new ViewContext
        {
            HttpContext = httpContext,
            RouteData = new RouteData(),
        };
        viewContext.RouteData.Values["id"] = "42";

        _cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Options.Create(new CacheTagHelperOptions())), HtmlEncoder.Default)
        {
            ViewContext = viewContext,
            VaryBy = "products",
            VaryByQuery = "category,page",
            VaryByHeader = "Accept-Language",
            VaryByCookie = "theme",
            VaryByRoute = "id",
        };
        _distributedCacheTagHelper = new DistributedCacheTagHelper(null, HtmlEncoder.Default)
        {
            ViewContext = viewContext,
            Name = "products",
            VaryByQuery = "category,page",
            VaryByHeader = "Accept-Language",
            VaryByCookie = "theme",
            VaryByRoute = "id",
        };
        _tagHelperContext = new TagHelperContext("cache", new TagHelperAttributeList(), new Dictionary<object, object>(), "unique-id");
    }

    [Benchmark]
    public string SerializeKey() => new CacheTagKey(_cacheTagHelper, _tagHelperContext).GenerateKey();

    [Benchmark]
    public string SerializeAndHashKey() => new CacheTagKey(_distributedCacheTagHelper).GenerateHashedKey();
}
