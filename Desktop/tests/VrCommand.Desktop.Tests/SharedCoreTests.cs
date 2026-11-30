using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using VrCommand.Iot;
using VrCommand.Vehicle;
using Xunit;

namespace VrCommand.Desktop.Tests
{
    /// <summary>The Unity app's Vehicle/Core and Iot/Core, compiled from Assets/ into the desktop app.</summary>
    public class MavlinkTests
    {
        [Fact]
        public void HeartbeatRoundTrips()
        {
            var payload = new byte[9];
            payload[4] = MavConst.MAV_TYPE_GCS;
            var frame = new MavEncoder().Encode(MavMsg.HEARTBEAT, payload);
            var parser = new MavParser();
            var packets = new List<MavPacket>();
            parser.Feed(frame, 0, frame.Length, packets);
            Assert.Single(packets);
            Assert.Equal(MavMsg.HEARTBEAT, packets[0].MsgId);
            Assert.Equal(255, packets[0].SysId);
        }

        [Fact]
        public void CorruptedFrameIsRejected()
        {
            var frame = new MavEncoder().Encode(MavMsg.HEARTBEAT, new byte[9]);
            frame[^1] ^= 0xFF;
            var parser = new MavParser();
            var packets = new List<MavPacket>();
            parser.Feed(frame, 0, frame.Length, packets);
            Assert.Empty(packets);
            Assert.Equal(1, parser.CrcErrors);
        }
    }

    public class IntentArbiterTests
    {
        const double T = 100;

        [Fact]
        public void MotionNeedsAirborne()
        {
            var a = new IntentArbiter();
            Assert.False(a.Submit("forward", T, T).Accepted);
            Assert.True(a.Submit("takeoff", T, T).Accepted);
            Assert.True(a.Submit("left", T + 0.5, T + 0.5).Accepted);
        }

        [Fact]
        public void SafetyRules()
        {
            var a = new IntentArbiter();
            a.Submit("takeoff", T, T);
            Assert.False(a.Submit("left", T + 0.1, T + 0.1).Accepted);      // MinInterval
            Assert.False(a.Submit("disarm", T + 1, T + 1).Accepted);        // never disarm in the air
            Assert.False(a.Submit("land", T, T + 3).Accepted);              // stale command
            Assert.False(a.Submit("dance", T + 4, T + 4).Accepted);         // unknown word
        }

        [Fact]
        public void EegAliasesMapToVehicleIntents()
        {
            Assert.True(IntentVocab.TryParse("grasp", out var i));
            Assert.Equal(VehicleIntent.Takeoff, i);
            Assert.True(IntentVocab.TryParse("stop", out i));
            Assert.Equal(VehicleIntent.Hover, i);
        }
    }

    public class IotHubLoopbackTests
    {
        const string Key = "test-key";

        [Fact]
        public void RegisterApproveCommandAck()
        {
            var hub = new IotHub(new IotHubOptions { Port = 0, SharedKey = Key, Mdns = false });
            Assert.True(hub.Start(), hub.StartError);
            try
            {
                using var dev = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                dev.Client.ReceiveTimeout = 2000;
                var hubEp = new IPEndPoint(IPAddress.Loopback, hub.Port);
                void Send(Dictionary<string, object> m) { var b = IotProtocol.Frame(Key, m); dev.Send(b, b.Length, hubEp); }
                Dictionary<string, object> Recv()
                {
                    var any = new IPEndPoint(IPAddress.Any, 0);
                    var b = dev.Receive(ref any);
                    Assert.Equal(IotProtocol.UnframeResult.Ok, IotProtocol.Unframe(b, b.Length, Key, true, out var m));
                    return m;
                }

                Send(new Dictionary<string, object>
                {
                    ["t"] = "register", ["id"] = "lamp1", ["name"] = "Desk lamp", ["qr"] = "masa_lambasi",
                    ["commands"] = new List<object>
                    {
                        new Dictionary<string, object> { ["id"] = "bright", ["type"] = "slider", ["min"] = 0, ["max"] = 100, ["step"] = 10 },
                    },
                });
                Assert.Equal("reg_ack", Recv().Str("t"));
                Assert.Single(hub.GetDevices(IotApproval.Pending));
                Assert.Equal(0, hub.SendCommand("lamp1", "bright", 40, out var refused));
                Assert.NotNull(refused);

                hub.Accept("lamp1");
                Assert.Equal("lamp1", hub.FindByQr("masa_lambasi")?.Id);
                long r = hub.SendCommand("lamp1", "bright", 47, out var err);
                Assert.True(r != 0, err);
                var cmd = Recv();
                while (cmd.Str("t") != "cmd") cmd = Recv();
                Assert.Equal(50.0, cmd.Num("value"));   // snapped to the slider step

                Send(new Dictionary<string, object> { ["t"] = "ack", ["id"] = "lamp1", ["ref"] = (double)r, ["ok"] = true });
                bool result = false;
                var until = DateTime.UtcNow.AddSeconds(2);
                while (!result && DateTime.UtcNow < until)
                {
                    while (hub.Events.TryDequeue(out var e)) if (e.Kind == IotEventKind.CommandResult && e.Ok) result = true;
                    Thread.Sleep(10);
                }
                Assert.True(result);

                var forged = Encoding.UTF8.GetBytes("VRC1 deadbeef\n{\"t\":\"hb\",\"id\":\"lamp1\"}");
                dev.Send(forged, forged.Length, hubEp);
                bool warned = false;
                until = DateTime.UtcNow.AddSeconds(2);
                while (!warned && DateTime.UtcNow < until)
                {
                    while (hub.Events.TryDequeue(out var e)) if (e.Kind == IotEventKind.Warning) warned = true;
                    Thread.Sleep(10);
                }
                Assert.True(warned);
            }
            finally { hub.Stop(); }
        }
    }
}
