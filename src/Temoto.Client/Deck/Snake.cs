using Avalonia;

namespace Temoto.Client.Deck;

/// <summary>
/// The icon's brush stroke let loose: it wanders over a grid of the icon's side, going straight on or turning a
/// rounded corner at each crossing. Three turns the same way bring it back into the icon's box.
/// Several on one grid keep out of each other's way, as far as there is a way.
/// </summary>
internal sealed class Snake
{
    /// <summary>Of the side: how far from a crossing a turn begins, how long the stroke is (the icon's goes 322° around), and how fast it goes in a second.</summary>
    private const double Corner = 0.3, Length = 3.116;
    private const double TurnLength = 1 - 2 * Corner + Corner * Math.PI / 2;
    /// <summary>How far past the last corner it's still a box, though it goes on elsewhere.</summary>
    private const double Leaving = 0.35;
    /// <summary>How far past the third corner its tail is in too, if it came around a corner the other way.</summary>
    private const double TailIn = 0.31;
    private const int Kept = 6, MostRound = 7;
    /// <summary>The crossings it holds against others: those under it, and a box's fourth though its tail has just left.</summary>
    private const int Held = 5;

    /// <summary>The way through one crossing, from halfway before it to halfway after.</summary>
    private readonly record struct Tile((int X, int Y) At, (int X, int Y) In, int Turn, double From)
    {
        public double Size => Turn == 0 ? 1 : TurnLength;
        /// <summary>y goes down, so 1 turns right.</summary>
        public (int X, int Y) Out => Turn == 0 ? In : (-Turn * In.Y, Turn * In.X);
    }

    private readonly Random _random;
    private readonly int _columns, _rows;
    private readonly double _side;
    private readonly Point _corner;
    private readonly List<Tile> _tiles = [];
    private readonly double _speed;
    private IReadOnlyList<Snake> _all = [];
    private double _head;
    private double _boxFor, _awayFor = 10;
    private Point _box;

    private Snake(Size size, double side, int seed, double startAt, double speed)
    {
        _speed = speed;
        _random = new Random(seed);
        _side = side;
        _columns = Math.Max(2, (int)((size.Width - side / 2) / side) + 1);
        _rows = Math.Max(2, (int)((size.Height - side / 2) / side) + 1);
        _corner = new Point((size.Width - (_columns - 1) * side) / 2, (size.Height - (_rows - 1) * side) / 2);
        _tiles.Add(new Tile((0, (int)(_rows * startAt)), (1, 0), 0, 0));
    }

    /// <summary>Some on the same grid, spread out, each at a pace of its own.</summary>
    public static Snake[] Several(int count, Size size, double side, int seed)
    {
        var all = Enumerable.Range(0, count).Select(i => new Snake(size, side, seed * 31 + i, (i + 0.5) / count, 0.68 + 0.07 * i)).ToArray();
        foreach (var snake in all)
            snake._all = all;
        for (var i = 0; i < Kept; i++)
        {
            foreach (var snake in all)
                snake.Grow();
        }
        foreach (var snake in all)
            snake._head = snake._tiles[^1].From;
        return all;
    }

    private bool Holds((int X, int Y) at) => Next(_tiles[^1]) == at || _tiles.TakeLast(Held).Any(t => t.At == at);

    private static (int X, int Y) Next(Tile tile) => (tile.At.X + tile.Out.X, tile.At.Y + tile.Out.Y);

    private bool IsTaken((int X, int Y) at) => _all.Any(s => s != this && s.Holds(at));

    private bool IsOnGrid((int X, int Y) at) => at.X >= 0 && at.X < _columns && at.Y >= 0 && at.Y < _rows;

    /// <summary>How open a way is: next to nothing if another's there, and little if it soon comes to a dead end.</summary>
    private double Room(Tile tile) => Ahead(tile, 4) switch { 0 => 0.0001, 1 => 0.002, 2 => 0.02, 3 => 0.3, _ => 1 };

    /// <summary>How many crossings on from this one it could get, up to <paramref name="most"/>.</summary>
    private int Ahead(Tile tile, int most)
    {
        var next = Next(tile);
        if (most == 0 || !IsOnGrid(next) || IsTaken(next))
            return 0;
        var best = 0;
        for (var turn = -1; turn <= 1 && best < most - 1; turn++)
            best = Math.Max(best, Ahead(new Tile(next, tile.Out, turn, 0), most - 1));
        return 1 + best;
    }

    public double Side => _side;

    /// <summary>It's in the icon's shape, or was; for how many seconds, and since when it isn't.</summary>
    public (bool IsBox, double For, Point Middle) Box => (IsBox, IsBox ? _boxFor : _awayFor, _box);

    public void Advance(double seconds)
    {
        for (var left = seconds * _speed; left > 0; left -= 0.1)
        {
            var step = Math.Min(left, 0.1);
            _head += step;
            while (_head >= _tiles[^1].From + _tiles[^1].Size)
                Grow();
            var wasBox = _boxFor > 0;
            if (IsBox)
            {
                _box = Middle;
                (_boxFor, _awayFor) = (_boxFor + step / _speed, 0);
            }
            else
            {
                (_boxFor, _awayFor) = (0, wasBox ? step / _speed : _awayFor + step / _speed);
            }
        }
    }

    /// <summary>Its head's last three crossings were turns the same way, so its tail is on the side it's on or about to come to.</summary>
    private bool IsBox => _tiles[^2].Turn is var turn and not 0 && _tiles[^3].Turn == turn && _tiles[^4].Turn == turn
        && (_tiles[^1].Turn == turn || _head - _tiles[^1].From < Leaving)
        && (_tiles[^5].Turn != -turn || _head - _tiles[^1].From > TailIn);

    /// <summary>Between two opposite corners.</summary>
    private Point Middle
    {
        get
        {
            var (a, b) = (Place(_tiles[^2].At), Place(_tiles[^4].At));
            return new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        }
    }

    /// <summary>Points along it from the head, 0, to the tail, 1, each with the way it goes there.</summary>
    public (Point At, Vector Way) Along(double share)
    {
        var from = _head - share * Length;
        var tile = _tiles[0];
        for (var i = _tiles.Count - 1; i > 0; i--)
        {
            if (_tiles[i].From > from)
                continue;
            tile = _tiles[i];
            break;
        }
        var into = from - tile.From;
        var (way, center) = (new Vector(tile.In.X, tile.In.Y), Place(tile.At));
        const double straight = 0.5 - Corner;
        if (tile.Turn == 0 || into <= straight)
            return (center + way * ((into - 0.5) * _side), way);
        var next = new Vector(tile.Out.X, tile.Out.Y);
        if (into >= TurnLength - straight)
            return (center + next * ((into - TurnLength + 0.5) * _side), next);
        var angle = (into - straight) / Corner;
        var middle = center + (next - way) * (Corner * _side);
        return (middle + (way * Math.Sin(angle) - next * Math.Cos(angle)) * (Corner * _side), way * Math.Cos(angle) + next * Math.Sin(angle));
    }

    private Point Place((int X, int Y) at) => _corner + new Vector(at.X, at.Y) * _side;

    /// <summary>Chooses what to do at the crossing after the last.</summary>
    private void Grow()
    {
        var last = _tiles[^1];
        var (way, at) = (last.Out, (X: last.At.X + last.Out.X, Y: last.At.Y + last.Out.Y));
        var from = last.From + last.Size;
        var round = 0;
        while (round < _tiles.Count && last.Turn != 0 && _tiles[^(round + 1)].Turn == last.Turn)
            round++;
        // Two turns the same way invite a third, for the box, and a fourth always follows, or it would be gone in no time.
        double Wish(int turn) => round == 3 && turn != last.Turn ? 0.00001 : turn == 0 ? 1 : turn != last.Turn ? 0.8 : round >= MostRound ? 0 : round >= 3 ? 4 : round == 2 ? 3 : 1;
        var ways = new[] { 0, -1, 1 }.Select(turn => new Tile(at, way, turn, from)).Where(t => IsOnGrid(Next(t)))
            .Select(t => (Tile: t, Wish: Wish(t.Turn) * Room(t))).ToArray();
        var pick = _random.NextDouble() * ways.Sum(w => w.Wish);
        var chosen = ways.MaxBy(w => w.Wish).Tile;
        foreach (var (tile, wish) in ways)
        {
            pick -= wish;
            if (pick >= 0)
                continue;
            chosen = tile;
            break;
        }
        _tiles.Add(chosen);
        if (_tiles.Count > Kept)
            _tiles.RemoveAt(0);
    }
}
