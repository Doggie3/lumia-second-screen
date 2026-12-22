namespace LumiaSecondScreen;

/// <summary>Maps normalized taps on the phone to the PC mouse for the selected capture rectangle.</summary>
internal sealed class InputInjector
{
    private readonly CaptureEngine _capture;
    private readonly object _gate = new();
    private bool _leftButtonDown;

    public InputInjector(CaptureEngine capture) => _capture = capture;

    public bool Handle(TouchEvent touch)
    {
        if (double.IsNaN(touch.X) || double.IsNaN(touch.Y) || touch.X < 0 || touch.X > 1 || touch.Y < 0 || touch.Y > 1)
        {
            return false;
        }
        if (touch.Action is not ("down" or "move" or "up" or "cancel")) return false;

        lock (_gate)
        {
            var rect = _capture.LastSourceRect;
            if (rect.Width <= 0 || rect.Height <= 0) return false;
            int screenX = rect.Left + (int)Math.Round(Math.Clamp(touch.X, 0, 1) * (rect.Width - 1));
            int screenY = rect.Top + (int)Math.Round(Math.Clamp(touch.Y, 0, 1) * (rect.Height - 1));

            switch (touch.Action)
            {
                case "down":
                    if (_leftButtonDown) NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    _leftButtonDown = true;
                    NativeMethods.SetCursorPos(screenX, screenY);
                    NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                    return true;
                case "move":
                    if (!_leftButtonDown) return true;
                    NativeMethods.SetCursorPos(screenX, screenY);
                    return true;
                case "up":
                    if (!_leftButtonDown) return true;
                    NativeMethods.SetCursorPos(screenX, screenY);
                    NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    _leftButtonDown = false;
                    return true;
                case "cancel":
                    ReleaseLocked();
                    return true;
            }
        }
        return false;
    }

    public void Release()
    {
        lock (_gate) ReleaseLocked();
    }

    private void ReleaseLocked()
    {
        if (!_leftButtonDown) return;
        NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        _leftButtonDown = false;
    }
}
