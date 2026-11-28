using System;
using System.Collections.Generic;

namespace VrCommand.Vehicle
{
    public enum VehicleIntent
    {
        Takeoff, Land, Hover, Rtl, Arm, Disarm,
        Forward, Back, Left, Right, Up, Down, YawLeft, YawRight,
    }

    public static class IntentVocab
    {
        static readonly Dictionary<string, VehicleIntent> words = new Dictionary<string, VehicleIntent>(StringComparer.OrdinalIgnoreCase)
        {
            {"takeoff", VehicleIntent.Takeoff}, {"land", VehicleIntent.Land}, {"hover", VehicleIntent.Hover},
            {"rtl", VehicleIntent.Rtl}, {"arm", VehicleIntent.Arm}, {"disarm", VehicleIntent.Disarm},
            {"forward", VehicleIntent.Forward}, {"back", VehicleIntent.Back}, {"left", VehicleIntent.Left},
            {"right", VehicleIntent.Right}, {"up", VehicleIntent.Up}, {"down", VehicleIntent.Down},
            {"yaw_left", VehicleIntent.YawLeft}, {"yaw_right", VehicleIntent.YawRight},
            {"grasp", VehicleIntent.Takeoff}, {"release", VehicleIntent.Land}, {"stop", VehicleIntent.Hover},
        };

        public static bool TryParse(string word, out VehicleIntent intent)
        {
            intent = default;
            return word != null && words.TryGetValue(word.Trim(), out intent);
        }

        public static string Word(VehicleIntent i) => i switch
        {
            VehicleIntent.YawLeft => "yaw_left", VehicleIntent.YawRight => "yaw_right",
            _ => i.ToString().ToLowerInvariant(),
        };

        public static bool IsMotion(VehicleIntent i) => i >= VehicleIntent.Forward;
    }

    public struct IntentDecision
    {
        public bool Accepted;
        public VehicleIntent Intent;
        public string Reason;
    }

    public class IntentArbiter
    {
        public double MinInterval = 0.3, MaxAge = 1.0, LinkTimeout = 1.0, Settle = 3.0;
        public bool Airborne { get; private set; }
        double lastAccept = double.NegativeInfinity, lastLink = double.NaN;
        bool linkLostReported;

        public void VehicleState(bool armed, int landedState, double now)
        {
            if (now - lastAccept <= Settle) return;
            Airborne = landedState >= 1 && landedState <= 4 ? landedState != 1 : armed;
        }

        public void LinkSeen(double now) { lastLink = now; linkLostReported = false; }

        public IntentDecision Submit(string word, double tSource, double now)
        {
            if (!IntentVocab.TryParse(word, out var i)) return Reject($"bilinmeyen komut '{word}'");
            return Submit(i, tSource, now);
        }

        public IntentDecision Submit(VehicleIntent i, double tSource, double now)
        {
            if (now - tSource > MaxAge) return Reject($"bayat ({now - tSource:F2} s önce)");
            if (now - lastAccept < MinInterval) return Reject("önceki komuta çok yakın");
            if (i == VehicleIntent.Takeoff && Airborne) return Reject("zaten havada");
            if ((IntentVocab.IsMotion(i) || i == VehicleIntent.Land) && !Airborne) return Reject("havada değil");
            if (i == VehicleIntent.Disarm && Airborne) return Reject("havadayken disarm reddedildi (önce iniş)");
            lastAccept = now;
            if (i == VehicleIntent.Takeoff) Airborne = true;
            else if (i == VehicleIntent.Land) Airborne = false;
            return new IntentDecision { Accepted = true, Intent = i, Reason = "tamam" };
        }

        static IntentDecision Reject(string why) => new IntentDecision { Accepted = false, Reason = why };

        public bool CheckLinkLost(double now)
        {
            if (!Airborne || double.IsNaN(lastLink) || linkLostReported) return false;
            if (now - lastLink > LinkTimeout) { linkLostReported = true; return true; }
            return false;
        }
    }

    public class IntentExecutor
    {
        public float TakeoffAlt = 3f, Speed = 1f, YawRate = 0.5f, MoveTime = 1f;
        public double ArmTimeout = 120, ModeTimeout = 5;
        public string State { get; private set; } = "boşta";
        public event Action<string> Log;

        readonly VehicleLink link;
        enum Phase { Idle, WaitGuided, Arming, WaitAirborne }
        Phase phase = Phase.Idle;
        double phaseStart, lastTry, motionUntil;
        float[] motion;
        bool moving;

        public IntentExecutor(VehicleLink link) { this.link = link; }

        void Say(string s) { State = s; Log?.Invoke(s); }

        public void Execute(VehicleIntent i, double now)
        {
            switch (i)
            {
                case VehicleIntent.Takeoff:
                    motionUntil = 0;
                    phase = Phase.WaitGuided; phaseStart = now; lastTry = double.NegativeInfinity;
                    Say("kalkış: GUIDED moduna geçiliyor");
                    break;
                case VehicleIntent.Land:
                    phase = Phase.Idle; motionUntil = 0;
                    link.Land(); Say("iniş: LAND modu");
                    break;
                case VehicleIntent.Rtl:
                    phase = Phase.Idle; motionUntil = 0;
                    link.Rtl(); Say("eve dönüş: RTL modu");
                    break;
                case VehicleIntent.Hover:
                    motionUntil = 0; link.Velocity(0, 0, 0, 0); Say("havada dur");
                    break;
                case VehicleIntent.Arm:
                    link.SetMode("GUIDED"); link.Arm(true); Say("arm isteniyor (GUIDED)");
                    break;
                case VehicleIntent.Disarm:
                    phase = Phase.Idle; link.Arm(false); Say("disarm isteniyor");
                    break;
                default:
                    motion = MotionVector(i);
                    motionUntil = now + MoveTime;
                    SendMotion();
                    Say($"{IntentVocab.Word(i)} {MoveTime:F1} s");
                    break;
            }
        }

        float[] MotionVector(VehicleIntent i) => i switch
        {
            VehicleIntent.Forward => new[] { Speed, 0, 0, 0f }, VehicleIntent.Back => new[] { -Speed, 0, 0, 0f },
            VehicleIntent.Right => new[] { 0, Speed, 0, 0f }, VehicleIntent.Left => new[] { 0, -Speed, 0, 0f },
            VehicleIntent.Up => new[] { 0, 0, -Speed, 0f }, VehicleIntent.Down => new[] { 0, 0, Speed, 0f },
            VehicleIntent.YawRight => new[] { 0, 0, 0, YawRate }, VehicleIntent.YawLeft => new[] { 0, 0, 0, -YawRate },
            _ => new[] { 0f, 0, 0, 0 },
        };

        void SendMotion() { link.Velocity(motion[0], motion[1], motion[2], motion[3]); moving = true; }

        public void Tick(double now)
        {
            if (now < motionUntil) { if (now - lastMotionSend >= 0.1) { SendMotion(); lastMotionSend = now; } }
            else if (moving) { link.Velocity(0, 0, 0, 0); moving = false; }

            if (phase == Phase.Idle) return;
            var t = link.Snapshot();
            switch (phase)
            {
                case Phase.WaitGuided:
                    if (t.Mode == "GUIDED") { phase = Phase.Arming; phaseStart = now; lastTry = double.NegativeInfinity; Say("kalkış: arm ediliyor"); break; }
                    if (now - phaseStart > ModeTimeout) { phase = Phase.Idle; Say("kalkış iptal: GUIDED moduna geçilemedi"); break; }
                    if (now - lastTry >= 1.0) { link.SetMode("GUIDED"); lastTry = now; }
                    break;
                case Phase.Arming:
                    if (t.Armed)
                    {
                        link.Takeoff(TakeoffAlt);
                        phase = Phase.WaitAirborne; phaseStart = now; lastTry = now;
                        Say($"kalkış: {TakeoffAlt:F1} m'ye yükseliyor");
                        break;
                    }
                    if (now - phaseStart > ArmTimeout) { phase = Phase.Idle; Say("kalkış iptal: araç arm edilemedi (ön uçuş kontrolleri?)"); break; }
                    if (now - lastTry >= 2.0) { link.Arm(true); lastTry = now; if (now - phaseStart > 4) Say("kalkış: arm bekleniyor (EKF/GPS hazır mı?)"); }
                    break;
                case Phase.WaitAirborne:
                    if (t.AltRel > TakeoffAlt * 0.9) { phase = Phase.Idle; Say($"havada, {t.AltRel:F1} m"); break; }
                    if (!t.Armed) { phase = Phase.Idle; Say("kalkış iptal: araç disarm oldu"); break; }
                    if (t.LandedState == 1 && t.AltRel < 0.3 && now - lastTry >= 3.0) { link.Takeoff(TakeoffAlt); lastTry = now; }
                    if (now - phaseStart > 30) { phase = Phase.Idle; Say("kalkış: hedef irtifaya 30 sn'de ulaşılamadı"); }
                    break;
            }
        }
        double lastMotionSend;
    }
}
