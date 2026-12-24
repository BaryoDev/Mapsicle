using App;
using Xunit;

public class AppTests
{
    [Fact]
    public void Runs_and_maps_nothing() => Assert.NotNull(new Order());
}
