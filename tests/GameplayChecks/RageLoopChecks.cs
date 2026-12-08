using Latte.Modules;

// Closed-loop simulation of the Teleport Strike decision loop against a stand-in server. It checks the control logic only:
// that the verified loop never deadlocks, never clicks a weapon it knows is cooling down more than it must, learns the cooldown,
// leaves the hit window wide enough for a slow server, and escapes a reach arm that cannot hit. The stand-in encodes three
// assumptions taken from the 2026-12-06 Rivals log (weapon cooldown near one second, damage visible about 230 ms after the click,
// a ray that starts inside the head box registers nothing). It says nothing about whether the real server accepts a shot.
internal static class RageLoopChecks
{
    sealed record Outcome(int Strikes,int Hits,int FiredNoHit,int Duds,int Clicks,int Confirmed);
    static void Check(bool pass,string message){if(!pass)throw new Exception("FAIL: "+message);}

    internal static void Run()
    {
        // Cooldown 1.0 s, round trip 0.2 s, counter updates 0.12 s after the shot, hits need an eye at least 1 stud off the point.
        var verified=Verified(cooldown:1.0,oneWay:.1,hudDelay:.12,minReach:1.0,warmMisses:0,seconds:60);
        Console.WriteLine($"LOOP verified, 1.0 s cooldown: strikes={verified.Strikes} hits={verified.Hits} firedNoHit={verified.FiredNoHit} duds={verified.Duds} clicks={verified.Clicks}");
        Check(verified.FiredNoHit==0&&verified.Hits>=35,"the verified loop did not turn nearly every cooldown into a hit: "+verified);
        Check(verified.Duds<=3,"the verified loop kept clicking a weapon that was cooling down: "+verified);

        var fast=Verified(cooldown:.25,oneWay:.05,hudDelay:.05,minReach:1.0,warmMisses:0,seconds:30);
        Console.WriteLine($"LOOP verified, 0.25 s cooldown: strikes={fast.Strikes} hits={fast.Hits} firedNoHit={fast.FiredNoHit} duds={fast.Duds}");
        Check(fast.FiredNoHit==0&&fast.Hits>=40&&fast.Duds<=4,"the verified loop did not keep up with a fast weapon: "+fast);

        var slow=Verified(cooldown:1.0,oneWay:.3,hudDelay:.3,minReach:1.0,warmMisses:0,seconds:60);
        Console.WriteLine($"LOOP verified, 0.6 s round trip: strikes={slow.Strikes} hits={slow.Hits} firedNoHit={slow.FiredNoHit} duds={slow.Duds}");
        Check(slow.FiredNoHit==0&&slow.Hits>=30,"a slow server turned hits into misses: "+slow);

        // Start on the worst arm (eye inside the head box): the loop must climb out within a few fired shots and then hit every one.
        var stuck=Verified(cooldown:1.0,oneWay:.1,hudDelay:.12,minReach:1.0,warmMisses:12,seconds:60);
        Console.WriteLine($"LOOP verified, starting inside the head box: strikes={stuck.Strikes} hits={stuck.Hits} firedNoHit={stuck.FiredNoHit}");
        Check(stuck.FiredNoHit<=3&&stuck.Hits>=30,"the loop did not escape a reach that cannot hit: "+stuck);

        // A target running at 20 studs/s with the server 0.3 s ahead of the picture: the foresight has to find it and then hit every shot.
        var runner=Verified(cooldown:1.0,oneWay:.1,hudDelay:.12,minReach:1.0,warmMisses:0,seconds:60,speed:20,trueLead:.3);
        Console.WriteLine($"LOOP verified, runner 20 studs/s, server 300 ms ahead: strikes={runner.Strikes} hits={runner.Hits} firedNoHit={runner.FiredNoHit}");
        Check(runner.FiredNoHit<=8&&runner.Hits>=30,"the foresight did not find where a running target is: "+runner);
        var runnerFast=Verified(cooldown:1.0,oneWay:.1,hudDelay:.12,minReach:1.0,warmMisses:0,seconds:60,speed:20,trueLead:.12);
        Check(runnerFast.FiredNoHit<=8&&runnerFast.Hits>=30,"the foresight did not find a short server lead: "+runnerFast);
        // The old loop on the same weapon and server, with the hitbox rule satisfied, to show what the log measured.
        var old=Legacy(cooldown:1.0,oneWay:.1,hudDelay:.12,seconds:60);
        Console.WriteLine($"LOOP legacy, 1.0 s cooldown: strikes={old.Strikes} confirmed={old.Confirmed} real hits={old.Hits} duds={old.Duds}");
        Check(old.Confirmed*2<old.Strikes,"the legacy model no longer reproduces the logged miss rate: "+old);
        Check(verified.Hits>=old.Hits&&verified.Clicks*2<old.Clicks,"the verified loop did not land at least as many hits with far fewer clicks than the legacy loop: "+verified+" vs "+old);
    }

    // The stand-in server and weapon. A click fires if the cooldown is over and the magazine is not empty; the counter changes
    // hudDelay later; damage lands 2 * oneWay after the click when the eye was far enough from the point.
    sealed class Range
    {
        internal double Cooldown,OneWay,HudDelay,MinReach,LastShot=-100;
        internal int Magazine=100000,Hud=100000;
        internal double Health=1e9;
        internal readonly List<(double At,int Kind,double Reach)> Pending=new();
        internal int RealHits,RealDuds;
        internal bool Click(double now,double reach,double offTarget=0)
        {
            if(now<LastShot+Cooldown||Magazine<=0){RealDuds++;return false;}
            LastShot=now;Magazine--;Pending.Add((now+HudDelay,0,reach));Pending.Add((now+2*OneWay,1,offTarget<=1.0?reach:0));return true;
        }
        internal void Advance(double now)
        {
            for(int i=Pending.Count-1;i>=0;i--)
            {
                if(Pending[i].At>now)continue;
                var e=Pending[i];Pending.RemoveAt(i);
                if(e.Kind==0)Hud--;else if(e.Reach>=MinReach){Health-=50;RealHits++;}
            }
        }
    }

    // speed/trueLead: the target moves at speed studs/s and the server has it trueLead seconds ahead of what the client draws.
    static Outcome Verified(double cooldown,double oneWay,double hudDelay,double minReach,int warmMisses,double seconds,double speed=0,double trueLead=0)
    {
        var range=new Range{Cooldown=cooldown,OneWay=oneWay,HudDelay=hudDelay,MinReach=minReach};
        var strike=new RageStrike();var weapon=new RageWeapon();var reach=new RageReach();
        var hitLatency=new RageLatency();var ammoLatency=new RageLatency();var fore=new RageForesight();
        for(int i=0;i<warmMisses;i++)reach.FiredNoHit(1);
        const double dt=.004,arrive=.04,settle=.08,stay=1.2;
        double now=0,ammoPoll=0,strikeStart=0,clickAt=0,firstClick=0,baseHealth=0,lateBase=0,lateClick=0,lateUntil=0;
        bool fired=false,hitSeen=false,late=false,open=false;int fireBase=0,clicks=0,strikes=0,hits=0,miss=0,duds=0,clickTotal=0;
        while(now<seconds)
        {
            now+=dt;range.Advance(now);
            if(now>=ammoPoll+.025){ammoPoll=now;weapon.Update(now,range.Hud);}
            // A hit that lands after the strike left corrects the count and widens the window (the module's RageLate).
            if(late&&now>=lateUntil)late=false;
            if(late&&range.Health<lateBase){late=false;hitLatency.Add(now-lateClick);if(miss>0)miss--;hits++;reach.Hit();fore.Hit();}
            bool clickedBefore=strike.Clicked;
            if(clickedBefore&&!hitSeen&&range.Health<baseHealth){hitSeen=true;hitLatency.Add(now-clickAt);}
            if(clickedBefore&&!fired&&weapon.Fires>fireBase){fired=true;if(clicks==1)ammoLatency.Add(now-firstClick);}
            bool wanted=strike.Active||weapon.Ready(now,out _);
            bool aligned=strike.Active&&!strike.Away&&now>=strikeStart+arrive;
            double retryEvery=Math.Clamp(ammoLatency.Window(.25,.15,.6,1.4),.15,.6),hitWindow=hitLatency.Window(.6,.35,1.2,1.7);
            var action=strike.Verify(now,true,wanted,aligned,8,settle,.06,true,fired,hitSeen,retryEvery,hitWindow,stay);
            switch(action)
            {
                case StrikeAction.Strike:
                    strikes++;strikeStart=now;fired=false;hitSeen=false;clicks=0;fireBase=weapon.Fires;baseHealth=range.Health;late=false;break;
                case StrikeAction.Click:
                    clicks++;clickTotal++;clickAt=now;weapon.Clicked(now,strike.Shots==1);
                    if(strike.Shots==1){firstClick=now;fireBase=weapon.Fires;open=true;}
                    range.Click(now,reach.Distance,Math.Abs(fore.Seconds-trueLead)*speed);break;
                case StrikeAction.Away:
                case StrikeAction.Home:
                    if(open)
                    {
                        open=false;
                        bool shot=fired||hitSeen;
                        if(hitSeen){hits++;reach.Hit();fore.Hit();if(hitLatency.Count>0)fore.Seed(hitLatency.Max);}
                        else if(shot){miss++;if(speed>=RageForesight.MovingSpeed)fore.MovingMiss();else reach.FiredNoHit(1);}else duds++;
                        late=shot&&!hitSeen;lateBase=baseHealth;lateClick=clickAt;lateUntil=now+1.5;
                        weapon.Resolve(shot,Math.Max(1,clicks));
                    }
                    break;
            }
        }
        return new Outcome(strikes,hits,miss,duds,clickTotal,hits);
    }

    // The old loop: clicks as soon as the camera is aligned, leaves 35 ms later, scores the strike when the next one begins.
    static Outcome Legacy(double cooldown,double oneWay,double hudDelay,double seconds)
    {
        var range=new Range{Cooldown=cooldown,OneWay=oneWay,HudDelay=hudDelay,MinReach=1.0};
        var strike=new RageStrike();
        const double dt=.004,arrive=.04,settle=.08;
        double now=0,strikeStart=0,baseHealth=0;int strikes=0,confirmed=0,clickTotal=0;bool open=false,seen=false;
        while(now<seconds)
        {
            now+=dt;range.Advance(now);
            if(open&&!seen&&range.Health<baseHealth){seen=true;confirmed++;}
            bool aligned=strike.Active&&!strike.Away&&now>=strikeStart+arrive;
            var action=strike.Step(now,true,true,aligned,8,settle,.035,.06,true);
            switch(action)
            {
                case StrikeAction.Strike:strikes++;strikeStart=now;open=false;baseHealth=range.Health;break;
                case StrikeAction.Click:clickTotal++;open=true;seen=false;range.Click(now,2f);break;
            }
        }
        return new Outcome(strikes,range.RealHits,0,range.RealDuds,clickTotal,confirmed);
    }
}
