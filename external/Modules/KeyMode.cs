using System;

namespace Latte.Modules;

// How a keybind drives its feature: Always (key ignored), Toggle (each press flips it), Hold (active while held).
// Pure state, so it is checkable without the game. An unknown mode behaves as Hold, the safest of the three.
internal sealed class KeyActivation
{
    internal static readonly string[] Modes={"Always","Toggle","Hold"};
    bool latched;
    internal bool Latched=>latched;
    internal void Reset()=>latched=false;
    internal bool Update(string mode,bool down,bool pressedEdge)
    {
        switch(mode)
        {
            case "Always":return true;
            case "Toggle":if(pressedEdge)latched=!latched;return latched;
            default:return down;
        }
    }
}
