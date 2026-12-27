using Kadraj.Video;

namespace Kadraj.Effects;

/// <summary>A piece of the phone picture, in source pixels.</summary>
public readonly record struct View(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// Keeps the person in the middle, like a camera operator: finds them in the person mask, then moves
/// and zooms the view towards them. Small movements are ignored, and larger ones are followed with a
/// soft start and stop, so nobody gets seasick. The mask is computed on the view itself, so someone
/// at its edge pulls the view along, and someone who is gone lets it widen again.
/// </summary>
public sealed class AutoFrame
{
    const double MaxZoom = 1.7;        // more would show the phone picture's own pixels
    const double RoomAround = 2.2;     // view width compared with the person's width
    const double AboveHead = 0.12;     // empty space over the head, as part of the view's height
    const double MoveAt = 0.07, ResizeAt = 0.15; // start moving when the aim is this far off...
    const double Settled = 0.012;      // ...and stop when it is this close
    const double SmoothTime = 0.55;    // seconds; roughly how long a move takes to get going
    const double LostAfter = 1.5;      // seconds without a person before widening

    /// <summary>Where the person is, as parts of the picture the mask was made from (0..1).</summary>
    public readonly record struct Person(double Left, double Right, double Top, double Bottom, double Centre);

    (int Sw, int Sh, int W, int H) _shape;
    double _fullWidth, _fullHeight;    // the widest view that fills the output
    double _x, _y, _width;             // the view's centre and width now
    double _vx, _vy, _vw;
    double _aimX, _aimY, _aimWidth;
    bool _moving;
    double _unseen;
    double _personWidth;

    /// <summary>The view for the next frame, <paramref name="seconds"/> after the previous one.</summary>
    public View Next(int sourceWidth, int sourceHeight, int width, int height, double seconds)
    {
        var shape = (sourceWidth, sourceHeight, width, height);
        if (shape != _shape)
        {
            // New phone, turned phone or another output size: start from the whole picture.
            _shape = shape;
            double aspect = (double)width / height;
            _fullWidth = Math.Min(sourceWidth, sourceHeight * aspect);
            _fullHeight = _fullWidth / aspect;
            (_x, _y, _width) = (sourceWidth / 2.0, sourceHeight / 2.0, _fullWidth);
            Widen();
            _vx = _vy = _vw = _unseen = _personWidth = 0;
            _moving = false;
        }

        seconds = Math.Clamp(seconds, 0, 0.1); // after a pause, continue instead of jumping
        _unseen += seconds;
        if (_unseen > LostAfter) Widen();

        double dx = Math.Abs(_aimX - _x) / _width, dy = Math.Abs(_aimY - _y) / _width, dw = Math.Abs(_aimWidth - _width) / _width;
        if (dx > MoveAt || dy > MoveAt || dw > ResizeAt) _moving = true;
        else if (dx < Settled && dy < Settled && dw < Settled) _moving = false;

        // Standing still is also a target: a move that ends early slows down instead of stopping dead.
        _x = Damp(_x, _moving ? _aimX : _x, ref _vx, seconds);
        _y = Damp(_y, _moving ? _aimY : _y, ref _vy, seconds);
        _width = Math.Clamp(Damp(_width, _moving ? _aimWidth : _width, ref _vw, seconds), _fullWidth / MaxZoom, _fullWidth);

        double viewHeight = _width * _fullHeight / _fullWidth;
        _x = Math.Clamp(_x, _width / 2, sourceWidth - _width / 2);
        _y = Math.Clamp(_y, viewHeight / 2, sourceHeight - viewHeight / 2);
        return new View(_x - _width / 2, _y - viewHeight / 2, _width, viewHeight);
    }

    /// <summary>Takes in a new mask and the view it was made from.</summary>
    public void See(PersonMask mask, View view)
    {
        if (Find(mask) is not { } person) return;
        _unseen = 0;

        double left = view.X + person.Left * view.Width, right = view.X + person.Right * view.Width;
        double personWidth = Math.Max(right - left, 1);
        // Once the view cuts them off below, the shoulders may be out of sight and the person looks
        // narrower than they are. Zooming in on that would hide even more, so keep the earlier width.
        if (person.Bottom > 0.98 && view.Bottom < _shape.Sh - 2)
            personWidth = Math.Clamp(_personWidth, personWidth, personWidth / 0.6);
        _personWidth = personWidth;
        double width = Math.Clamp(personWidth * RoomAround, _fullWidth / MaxZoom, _fullWidth);
        double height = width * _fullHeight / _fullWidth;

        // Follow the head and shoulders, not a stretched-out arm, as long as everything stays in view.
        double centre = view.X + person.Centre * view.Width, slack = Math.Max(0, width * 0.46 - personWidth / 2);
        double middle = (left + right) / 2;
        centre = Math.Clamp(centre, middle - slack, middle + slack);

        // A head cut off by the view: the real top is further up, so keep going that way.
        double top = view.Y + (person.Top < 0.01 ? -0.1 : person.Top) * view.Height;

        _aimWidth = width;
        _aimX = Math.Clamp(centre, width / 2, _shape.Sw - width / 2);
        _aimY = Math.Clamp(top - AboveHead * height + height / 2, height / 2, _shape.Sh - height / 2);
    }

    void Widen() => (_aimX, _aimY, _aimWidth) = (_shape.Sw / 2.0, _shape.Sh / 2.0, _fullWidth);

    /// <summary>The person (or people) in a mask, or null when there is nobody.</summary>
    public static Person? Find(PersonMask mask)
    {
        const int step = 4;
        int columns = mask.Width / step, rows = mask.Height / step;
        if (columns == 0 || rows == 0) return null;

        var perColumn = new int[columns];
        var perRow = new int[rows];
        var rowSum = new long[rows];
        int total = 0;
        for (int y = 0; y < rows; y++)
            for (int x = 0, at = y * step * mask.Width; x < columns; x++, at += step)
            {
                if (mask.Alpha[at] < 128) continue;
                perColumn[x]++;
                perRow[y]++;
                rowSum[y] += x;
                total++;
            }
        if (total < columns * rows * 0.01) return null;

        // The outermost 1% on each side doesn't count, so stray specks don't widen the person.
        int left = 0, right = columns - 1;
        for (int sum = perColumn[left]; sum < total * 0.01; sum += perColumn[++left]) { }
        for (int sum = perColumn[right]; sum < total * 0.01; sum += perColumn[--right]) { }

        int enough = Math.Max(1, columns / 50), top = 0;
        while (top < rows - 1 && (perRow[top] < enough || perRow[top + 1] < enough)) top++;
        if (top == rows - 1) return null;

        int bottom = rows - 1;
        while (bottom > top && perRow[bottom] < enough) bottom--;
        long sumX = 0, count = 0;
        for (int y = top; y <= top + (bottom - top) * 2 / 5; y++) // the upper body
        {
            sumX += rowSum[y];
            count += perRow[y];
        }

        return new Person((double)left / columns, (right + 1.0) / columns, (double)top / rows, (bottom + 1.0) / rows, (sumX / (double)count + 0.5) / columns);
    }

    /// <summary>A critically damped spring: starts and stops softly and never overshoots a still target.</summary>
    static double Damp(double value, double target, ref double velocity, double seconds)
    {
        if (seconds <= 0) return value;
        double omega = 2 / SmoothTime, x = omega * seconds;
        double decay = 1 / (1 + x + 0.48 * x * x + 0.235 * x * x * x);
        double change = value - target, carry = (velocity + omega * change) * seconds;
        velocity = (velocity - omega * carry) * decay;
        return target + (change + carry) * decay;
    }
}
