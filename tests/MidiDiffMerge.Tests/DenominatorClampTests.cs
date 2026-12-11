namespace MidiDiffMerge.Tests;

public class DenominatorClampTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 8)]
    [InlineData(30, 1 << 30)]
    public void Denominator_PowerUpTo30_IsExact(int power, int expected)
    {
        var item = MidiItem.TimeSignature(0, 4, power);

        Assert.Equal(expected, item.Denominator);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(255)]
    public void Denominator_PowerAbove30_IsClampedPositive(int power)
    {
        var item = MidiItem.TimeSignature(0, 4, power);

        Assert.Equal(1 << 30, item.Denominator);
    }

    [Fact]
    public void ToBarBeat_WithDenominatorPower31_DoesNotThrowAndIsMonotonic()
    {
        var map = TempoMap.FromItems(480, [MidiItem.TimeSignature(0, 4, 31)]);

        var positions = new[] { 0L, 1, 100, 1000 }.Select(map.ToBarBeat).ToList();

        for (var i = 1; i < positions.Count; i++)
        {
            var prev = positions[i - 1];
            var cur = positions[i];
            Assert.True(
                Comparer<(long, int, long)>.Default.Compare((cur.Bar, cur.Beat, cur.Ticks), (prev.Bar, prev.Beat, prev.Ticks)) >= 0,
                $"Position at index {i} ({cur}) went backwards from ({prev}).");
        }

        Assert.All(positions, p => Assert.True(p.Bar >= 1));
    }
}
