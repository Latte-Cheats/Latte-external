using System;
using System.Numerics;

namespace Latte.Modules;

internal sealed class FlightPath
{
    Vector3? anchor;
    internal Vector3 Step(Vector3 observed,Vector3 velocity,float dt)
    {
        if(!GameState.Finite(observed)||!GameState.Finite(velocity)||!float.IsFinite(dt)||dt is <0 or >.1f)throw new ArgumentException("Invalid flight step");
        anchor??=observed;anchor+=velocity*dt;return anchor.Value;
    }
    internal void Shift(Vector3 delta){if(anchor.HasValue)anchor+=delta;}
    internal void Reset()=>anchor=null;
}
