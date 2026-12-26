using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Runtime;
using Android.Util;
using Android.Views;

namespace Connector.Android;

/// <summary>A disc with a picture, and rings around it that grow with the sound.</summary>
[Register("io.github.ngocanh0202.deskmate.PulseView")]
public sealed class PulseView : View
{
    readonly Paint _paint = new(PaintFlags.AntiAlias);
    Drawable? _picture;
    Color _disc, _front;
    float _level, _target;

    public PulseView(Context context, IAttributeSet? attributes) : base(context, attributes) { }
    PulseView(IntPtr handle, JniHandleOwnership owner) : base(handle, owner) { }

    /// <summary>From 0 to 1. The rings follow it smoothly.</summary>
    public float Level
    {
        set
        {
            float next = Math.Clamp(value, 0, 1);
            if (next == _target) return;
            _target = next;
            if (!ValueAnimator.AreAnimatorsEnabled()) _level = next;
            Invalidate();
        }
    }

    public void Look(int picture, Color disc, Color front)
    {
        (_disc, _front) = (disc, front);
        _picture = Context!.GetDrawable(picture)!.Mutate();
        _picture!.SetTint(front);
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float x = Width / 2f, y = Height / 2f, full = Math.Min(x, y), disc = full * 0.52f;
        // The outer rings show only when it is loud.
        for (int ring = 3; ring >= 1; ring--)
        {
            float grown = Math.Clamp(_level * 3 - (ring - 1) * 0.6f, 0, 1);
            if (grown <= 0) continue;
            _paint.Color = _disc;
            _paint.Alpha = 90 - ring * 20;
            canvas.DrawCircle(x, y, disc + (full - disc) * ring / 3 * grown, _paint);
        }
        _paint.Color = _disc;
        canvas.DrawCircle(x, y, disc, _paint);
        if (_picture is not null)
        {
            int half = (int)(disc * 0.5f);
            _picture.SetBounds((int)x - half, (int)y - half, (int)x + half, (int)y + half);
            _picture.Draw(canvas);
        }
        if (Math.Abs(_target - _level) < 0.004f) { _level = _target; return; }
        _level += (_target - _level) * (_target > _level ? 0.35f : 0.12f);
        PostInvalidateOnAnimation();
    }
}
