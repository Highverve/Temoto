using Avalonia;
using Temoto.Client.Deck;
using Xunit.Abstractions;

namespace Temoto.Tests;

public sealed class SnakeTests(ITestOutputHelper output)
{
    [Theory, InlineData(411, 890), InlineData(890, 411), InlineData(150, 150)]
    public void They_stay_in_sight_move_evenly_make_boxes_and_keep_apart(double width, double height)
    {
        var size = new Size(width, height);
        var side = Math.Sqrt(width * height) * 0.145;
        var (boxes, boxed, count, touching) = (0, 0, 0, 0);
        for (var seed = 0; seed < 8; seed++)
        {
            var snakes = Snake.Several(3, size, side, seed);
            var before = new Point?[3];
            var wasBox = new bool[3];
            for (var i = 0; i < 2500; i++, count++)
            {
                var all = new List<Point>[3];
                for (var n = 0; n < 3; n++)
                {
                    var snake = snakes[n];
                    snake.Advance(0.033);
                    var points = Enumerable.Range(0, 73).Select(p => snake.Along(p / 72.0)).ToList();
                    all[n] = points.ConvertAll(p => p.At);
                    Assert.All(points, p => Assert.True(new Rect(size).Contains(p.At)));
                    Assert.All(points, p => Assert.Equal(1, p.Way.Length, 6));
                    // No jumps, along it or from one frame to the next.
                    Assert.All(points.Zip(points.Skip(1)), p => Assert.InRange(((Vector)(p.First.At - p.Second.At)).Length, side * 0.035, side * 0.045));
                    if (before[n] is { } b)
                        Assert.InRange(((Vector)(points[0].At - b)).Length, side * 0.018, side * 0.029);
                    before[n] = points[0].At;
                    var (isBox, seconds, middle) = snake.Box;
                    boxes += isBox && !wasBox[n] ? 1 : 0;
                    wasBox[n] = isBox;
                    if (!isBox)
                        continue;
                    boxed++;
                    Assert.True(seconds > 0);
                    // All but a head just leaving is on the sides of the box, or a little inside at its corners.
                    foreach (var (at, _) in points.Skip(12))
                    {
                        var off = at - middle;
                        Assert.InRange(Math.Max(Math.Abs(off.X), Math.Abs(off.Y)), side * 0.40, side * 0.51);
                    }
                }
                bool Touch(int a, int b) => all[a].Any(p => all[b].Any(q => ((Vector)(p - q)).Length < side * 0.15));
                touching += Touch(0, 1) || Touch(0, 2) || Touch(1, 2) ? 1 : 0;
            }
        }
        output.WriteLine($"{width} by {height}: {boxes} boxes, {boxed / 3.0 / count:P0} of the time; touching {(double)touching / count:P1} of it");
        Assert.InRange(boxed / 3.0 / count, 0.1, 0.7);
        Assert.InRange((double)touching / count, 0, 0.03);
    }
}
