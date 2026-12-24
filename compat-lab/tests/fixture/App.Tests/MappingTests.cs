using System;
using System.Collections.Generic;
using App;
using Xunit;

public class MappingTests
{
    [Fact]
    public void Maps() => Assert.Equal("a", Mapping.Map(new Source { Name = "a" }).Name);

    [Fact]
    public void Runs_on_the_runtime_it_asks_for() => Assert.Equal(6, Environment.Version.Major);

    public static IEnumerable<object[]> Generated() => new[] { new object[] { Guid.NewGuid() } };

    [Theory]
    [MemberData(nameof(Generated))]
    public void Has_a_new_name_each_run(Guid id) => Assert.NotEqual(Guid.Empty, id);
}
