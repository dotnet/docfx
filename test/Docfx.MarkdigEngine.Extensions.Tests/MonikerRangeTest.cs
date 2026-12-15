// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.MarkdigEngine.Extensions;
using Xunit;

namespace Docfx.MarkdigEngine.Tests;

public class MonikerRangeTest
{
    [Fact]
    public void MonikerRangeTestGeneral()
    {
        //arrange
        var source = @"# Article 2

Shared content.

## Section 1

Shared content.

::: moniker range="">= myproduct-4.1""
## Section for myproduct-4.1 and Later

Some version-specific content here...

::: nested moniker zone is not allowed. So this line is in plain text.
Inline ::: should not end moniker zone.

::: moniker-end

## Section 2

Shared content.
";

        // assert
        var expected = @"<h1 id=""article-2"" sourceFile=""fake.md"" sourceStartLineNumber=""1"">Article 2</h1>
<p sourceFile=""fake.md"" sourceStartLineNumber=""3"">Shared content.</p>
<h2 id=""section-1"" sourceFile=""fake.md"" sourceStartLineNumber=""5"">Section 1</h2>
<p sourceFile=""fake.md"" sourceStartLineNumber=""7"">Shared content.</p>
<div class=""monikerRange"" range=""&gt;= myproduct-4.1"" data-moniker=""&gt;= myproduct-4.1"" sourceFile=""fake.md"" sourceStartLineNumber=""9"">
<h2 id=""section-for-myproduct-41-and-later"" sourceFile=""fake.md"" sourceStartLineNumber=""10"">Section for myproduct-4.1 and Later</h2>
<p sourceFile=""fake.md"" sourceStartLineNumber=""12"">Some version-specific content here...</p>
<p sourceFile=""fake.md"" sourceStartLineNumber=""14"">::: nested moniker zone is not allowed. So this line is in plain text.
Inline ::: should not end moniker zone.</p>
</div>
<h2 id=""section-2"" sourceFile=""fake.md"" sourceStartLineNumber=""19"">Section 2</h2>
<p sourceFile=""fake.md"" sourceStartLineNumber=""21"">Shared content.</p>
";
        TestUtility.VerifyMarkup(source, expected, lineNumber: true, filePath: "fake.md");
    }

    [Fact]
    public void MonikerRangeWithMultipleMonikers()
    {
        //arrange
        var source = @"::: moniker range=""moniker-1.0 || moniker-2.0  ||   moniker-3.0""
Content applies to moniker 1.0, 2.0 and 3.0.
::: moniker-end

::: moniker range=""moniker-4.0""
Content applies to moniker 4.0 only.
::: moniker-end
";

        // assert
        var expected = @"<div class=""monikerRange"" range=""moniker-1.0 || moniker-2.0  ||   moniker-3.0"" data-moniker=""moniker-1.0 moniker-2.0 moniker-3.0"">
<p>Content applies to moniker 1.0, 2.0 and 3.0.</p>
</div>
<div class=""monikerRange"" range=""moniker-4.0"" data-moniker=""moniker-4.0"">
<p>Content applies to moniker 4.0 only.</p>
</div>
";
        TestUtility.VerifyMarkup(source, expected);
    }

    [Fact]
    public void MonikerRangeTestInvalid()
    {
        //arrange
        var source = @"::: moniker range=""azure-rest-1.0";

        // assert
        var expected = @"<p>::: moniker range=&quot;azure-rest-1.0</p>
";
        TestUtility.VerifyMarkup(source, expected, ["invalid-moniker-range"]);
    }

    [Fact]
    public void MonikerRangeTestNotClosed()
    {
        //arrange
        var source1 = @"::: moniker range=""start""";
        var source2 = @"::: moniker range=""start""
::: moniker-end";

        // assert
        var expected = @"<div class=""monikerRange"" range=""start"" data-moniker=""start"">
</div>
";
        TestUtility.VerifyMarkup(source2, expected);
        TestUtility.VerifyMarkup(source1, expected, ["invalid-moniker-range"]);
    }

    [Fact]
    public void MonikerRangeWithCodeIndent()
    {
        var source = @"::: moniker range=""start""
    console.log(""hehe"")
::: moniker-end";
        var expected = @"<div class=""monikerRange"" range=""start"" data-moniker=""start"">
<pre><code>console.log(&quot;hehe&quot;)
</code></pre>
</div>
";
        TestUtility.VerifyMarkup(source, expected);
    }

    private static MonikerDefinition MonikerDefinition { get; } = new()
    {
        Monikers =
        [
            new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
            new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
            new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
            new Moniker { MonikerName = "net-10.0", ProductName = ".NET", Order = 100 },
        ],
    };

    [Fact]
    public void MonikerRangeIsEvaluatedAgainstTheMonikerDefinition()
    {
        // arrange
        var source = @"::: moniker range="">= net-8.0""
Content for net-8.0 and later.
::: moniker-end

::: moniker range=""> net-8.0 < net-10.0""
Content for net-9.0 only.
::: moniker-end

::: moniker range=""net-7.0 || net-10.0""
Content for net-7.0 and net-10.0.
::: moniker-end
";

        // assert
        var expected = @"<div class=""monikerRange"" range=""&gt;= net-8.0"" data-moniker=""net-8.0 net-9.0 net-10.0"">
<p>Content for net-8.0 and later.</p>
</div>
<div class=""monikerRange"" range=""&gt; net-8.0 &lt; net-10.0"" data-moniker=""net-9.0"">
<p>Content for net-9.0 only.</p>
</div>
<div class=""monikerRange"" range=""net-7.0 || net-10.0"" data-moniker=""net-7.0 net-10.0"">
<p>Content for net-7.0 and net-10.0.</p>
</div>
";
        TestUtility.VerifyMarkup(source, expected, monikerDefinition: MonikerDefinition);
    }

    [Fact]
    public void MonikerRangeWithoutAMonikerDefinitionKeepsTheRange()
    {
        // arrange
        var source = @"::: moniker range="">= net-8.0""
Content for net-8.0 and later.
::: moniker-end
";

        // assert
        var expected = @"<div class=""monikerRange"" range=""&gt;= net-8.0"" data-moniker=""&gt;= net-8.0"">
<p>Content for net-8.0 and later.</p>
</div>
";
        TestUtility.VerifyMarkup(source, expected);
    }

    [Fact]
    public void MonikerRangeThatResolvesToNoMonikerIsDropped()
    {
        // arrange
        var source = @"::: moniker range=""< net-7.0""
Dropped content.
::: moniker-end

Kept content.
";

        // assert
        var expected = @"<p>Kept content.</p>
";
        TestUtility.VerifyMarkup(source, expected, ["empty-moniker-zone"], monikerDefinition: MonikerDefinition);
    }

    [Fact]
    public void MonikerRangeWithAMonikerThatIsNotDefinedWarns()
    {
        // arrange
        var source = @"::: moniker range=""net-11.0 || net-8.0""
Content for net-8.0.
::: moniker-end
";

        // assert
        var expected = @"<div class=""monikerRange"" range=""net-11.0 || net-8.0"" data-moniker=""net-8.0"">
<p>Content for net-8.0.</p>
</div>
";
        TestUtility.VerifyMarkup(source, expected, ["undefined-moniker"], monikerDefinition: MonikerDefinition);
    }

    [Fact]
    public void MonikerRangeThatDoesNotParseWarns()
    {
        // arrange
        var source = @"::: moniker range="">= ""
Content.
::: moniker-end
";

        // assert: the zone is dropped, its content with it
        TestUtility.VerifyMarkup(source, null, ["invalid-moniker-range", "invalid-moniker-range"], monikerDefinition: MonikerDefinition);
    }

    [Fact]
    public void MonikerRangeOfAnotherProductIsNotMixedIn()
    {
        // arrange
        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
                new Moniker { MonikerName = "azure-1.0", ProductName = "Azure", Order = 10 },
            ],
        };
        var source = @"::: moniker range="">= net-8.0""
Content for .NET 8 and later.
::: moniker-end
";

        // assert
        var expected = @"<div class=""monikerRange"" range=""&gt;= net-8.0"" data-moniker=""net-8.0 net-9.0"">
<p>Content for .NET 8 and later.</p>
</div>
";
        TestUtility.VerifyMarkup(source, expected, monikerDefinition: definition);
    }

    [Fact]
    public void MonikerRangeWithoutOrderComparesInListOrder()
    {
        // arrange
        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-10.0" },
                new Moniker { MonikerName = "net-9.0" },
                new Moniker { MonikerName = "net-8.0" },
            ],
        };
        var source = @"::: moniker range="">= net-9.0""
Content.
::: moniker-end
";

        // assert
        var expected = @"<div class=""monikerRange"" range=""&gt;= net-9.0"" data-moniker=""net-9.0 net-8.0"">
<p>Content.</p>
</div>
";
        TestUtility.VerifyMarkup(source, expected, monikerDefinition: definition);
    }

    [Fact]
    public void MonikerDefinitionIsEvaluatedAgainWhenItsMonikersChange()
    {
        // arrange
        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
            ],
        };

        // act
        var (monikers, errors) = definition.Evaluate("net-8.0");

        // assert: a moniker the definition doesn't contain
        Assert.Empty(monikers);
        Assert.Equal("undefined-moniker", Assert.Single(errors).Code);

        // The monikers assigned again: the definition is evaluated again from them
        definition.Monikers = [new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 }];
        (monikers, errors) = definition.Evaluate("net-8.0");
        Assert.Equal(["net-8.0"], monikers);
        Assert.Empty(errors);

        // A moniker added to the list
        definition.Monikers.Add(new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 });
        (monikers, errors) = definition.Evaluate(">= net-8.0");
        Assert.Equal(["net-8.0", "net-9.0"], monikers);

        // A moniker removed from the list
        definition.Monikers.RemoveAt(0);
        (monikers, errors) = definition.Evaluate("net-8.0");
        Assert.Empty(monikers);
        Assert.Equal("undefined-moniker", Assert.Single(errors).Code);
    }

    [Fact]
    public void MonikerDefinitionComparesProductNamesWithoutCase()
    {
        // arrange: the same product, spelled with another case
        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-7.0", ProductName = ".NET", Order = 70 },
                new Moniker { MonikerName = "net-8.0", ProductName = ".Net", Order = 80 },
            ],
        };

        // act
        var (monikers, errors) = definition.Evaluate(">= net-7.0");

        // assert: the monikers belong to one product, compared without case
        Assert.Equal(["net-7.0", "net-8.0"], monikers);
        Assert.Empty(errors);
    }

    [Fact]
    public void MonikerDefinitionReturnsTheErrorsOfARangeNextToItsMonikers()
    {
        // arrange
        var definition = new MonikerDefinition
        {
            Monikers =
            [
                new Moniker { MonikerName = "net-8.0", ProductName = ".NET", Order = 80 },
                new Moniker { MonikerName = "net-9.0", ProductName = ".NET", Order = 90 },
            ],
        };

        // act
        var (monikers, errors) = definition.Evaluate(">= net-8.0 < net-9.0 || net-7.0");

        // assert: the monikers the valid part covers, and the errors of the rest
        Assert.Equal(["net-8.0"], monikers);
        Assert.Equal("undefined-moniker", Assert.Single(errors).Code);
    }
}
