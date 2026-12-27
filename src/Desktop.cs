using System.Drawing;

namespace So8uj.MouseShare
{
    /// <summary>Everything Host and Client need from Windows (faked in the tests).</summary>
    internal interface IDesktop
    {
        Rectangle Screen { get; }
        Point Cursor { get; }
        void SetCursor(int x, int y);
        void MoveMouse(int x, int y);
        void Mouse(uint flags, int data);
        void Key(int vk, int scan, bool extended, bool down);
        /// <summary>Makes Windows draw the pointer even when no mouse is plugged in.</summary>
        void ForcePointer(bool on);
        /// <summary>Shows or hides the layer that hides this PC's cursor while another PC is controlled.</summary>
        void SetShield(bool on);
        string GetClipboard();
        void SetClipboard(string text);
    }
}
