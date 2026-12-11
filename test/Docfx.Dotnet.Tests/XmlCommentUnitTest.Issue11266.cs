// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using AwesomeAssertions;
using Xunit;

namespace Docfx.Dotnet.Tests;

public partial class XmlCommentUnitTest
{
    [Fact]
    public void Issue11266()
    {
        // Act
        var result = XmlComment.Parse(
            """
            <member>
                <summary>
                    <para>
                        The callback returns one of:
                        <list type="bullet">
                            <item>The original object.</item>
                            <item><see langword="null" /> to discard it.</item>
                        </list>
                        The callback is also called for a retry (<see cref="IsRetry" />).
                    </para>
                </summary>
            </member>
            """);

        // Assert
        var summary = result.Summary;
        summary.Should().BeEquivalentTo(
            """
            <p>
            The callback returns one of:

            <ul><li>The original object.</li><li><a href="https://learn.microsoft.com/dotnet/csharp/language-reference/keywords/null">null</a> to discard it.</li></ul>

            The callback is also called for a retry (<see cref="IsRetry"></see>).
            </p>
            """,
            options => options.IgnoringNewlineStyle());
    }
}
