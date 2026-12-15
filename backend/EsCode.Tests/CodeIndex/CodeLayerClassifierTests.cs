using EsCode.Application.Services.CodeIndex;

namespace EsCode.Tests.CodeIndex;

/// <summary>The documented layer rules, one example per rule and per precedence step.</summary>
public sealed class CodeLayerClassifierTests
{
    [Theory]
    // Project (assembly) names.
    [InlineData("EsCodeAI", "backend/EsCode.Api/Controllers/IndexController.cs", "api", "project *.Api")]
    [InlineData("EsCodeAI", "backend/EsCode.Application/Interfaces/IToolBroker.cs", "application", "project *.Application")]
    [InlineData("EsCodeAI", "backend/EsCode.Application/Models/CodeGraphNode.cs", "application", "project *.Application")]
    [InlineData("EsCodeAI", "backend/EsCode.Domain/Entities/Workspace.cs", "domain", "project *.Domain")]
    [InlineData("EsCodeAI", "backend/EsCode.Infrastructure/Tools/DefaultDenyToolBroker.cs", "infrastructure", "project *.Infrastructure")]
    // Tests win over everything else.
    [InlineData("EsCodeAI", "backend/EsCode.Tests/Api/RouteSnapshotTests.cs", "tests", "file name *Tests.cs")]
    [InlineData("EsCodeAI", "backend/EsCode.Tests/Agent/AgentTestHost.cs", "tests", "project *.Tests")]
    [InlineData("EsCodeAI", "desktop/src/features/chat/store.test.ts", "tests", "file name *.test.*")]
    [InlineData("shop", "services/tests/helpers.py", "tests", "directory tests")]
    [InlineData("shop", "pkg/test_orders.py", "tests", "file name test_*.py")]
    // A UI directory anywhere makes the file UI, whatever its inner folders are called.
    [InlineData("EsCodeAI", "desktop/src/services/indexApi.ts", "ui", "directory desktop")]
    [InlineData("EsCodeAI", "desktop/src/features/chat/components/ToolCallCard.tsx", "ui", "directory desktop")]
    [InlineData("shop", "src/features/cart/model.ts", "ui", "directory src/features")]
    [InlineData("shop", "src/components/Button.tsx", "ui", "directory components")]
    [InlineData("shop", "app/pages/index.tsx", "ui", "directory pages")]
    // Other directories: the deepest one decides.
    [InlineData("shop", "src/controllers/orderController.ts", "api", "directory controllers")]
    [InlineData("shop", "src/routes/orders.ts", "api", "directory routes")]
    [InlineData("shop", "src/services/orderService.ts", "application", "directory services")]
    [InlineData("shop", "src/use-cases/placeOrder.ts", "application", "directory use-cases")]
    [InlineData("shop", "src/models/order.ts", "domain", "directory models")]
    [InlineData("shop", "src/entities/order.ts", "domain", "directory entities")]
    [InlineData("shop", "src/repositories/orderRepository.ts", "infrastructure", "directory repositories")]
    [InlineData("shop", "src/persistence/db.ts", "infrastructure", "directory persistence")]
    [InlineData("shop", "src/clients/http.ts", "infrastructure", "directory clients")]
    [InlineData("shop", "api/src/services/orderService.ts", "application", "directory services")]
    // The root name is part of the location: it decides when nothing inside the root does.
    [InlineData("api", "src/index.ts", "api", "directory api")]
    [InlineData("api", "src/services/orderService.ts", "application", "directory services")]
    [InlineData("mobil", "src/App.tsx", "ui", "directory mobil")]
    [InlineData("mobil", "src/services/client.ts", "ui", "directory mobil")]
    // Nothing matches.
    [InlineData("shop", "src/index.ts", "other", "no rule matched")]
    [InlineData("shop", "Contests.cs", "other", "no rule matched")]
    [InlineData("", "README.md", "other", "no rule matched")]
    public void Classify_FollowsTheDocumentedRules(string root, string path, string layer, string rule)
    {
        var match = CodeLayerClassifier.Default.Classify(root, path);

        Assert.Equal(layer, match.Layer);
        Assert.Equal(rule, match.Rule);
    }

    [Fact]
    public void Classify_AcceptsWindowsSeparators_AndIgnoresCaseOfDirectories()
    {
        Assert.Equal("api", CodeLayerClassifier.Default.Classify("shop", "src\\Controllers\\OrderController.cs").Layer);
        Assert.Equal("infrastructure", CodeLayerClassifier.Default.Classify("shop", "SRC/REPOSITORIES/x.ts").Layer);
    }

    [Fact]
    public void Rules_CanBeReplaced()
    {
        var classifier = new CodeLayerClassifier([new CodeLayerRule(CodeLayers.Domain, CodeLayerRuleKind.Directory, "kernel")]);

        Assert.Equal(new CodeLayerMatch("domain", "directory kernel"), classifier.Classify("shop", "kernel/Order.cs"));
        Assert.Equal("other", classifier.Classify("shop", "src/controllers/x.ts").Layer);
    }

    [Fact]
    public void EveryLayerOfADefaultRule_IsAKnownLayer_AndLayersHaveAFixedOrder()
    {
        Assert.All(CodeLayerClassifier.DefaultRules, r => Assert.Contains(r.Layer, CodeLayers.Ordered));
        Assert.Equal(["ui", "api", "application", "domain", "infrastructure", "tests", "other"], CodeLayers.Ordered);
    }
}
