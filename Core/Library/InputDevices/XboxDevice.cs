using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DS4Windows.InputDevices
{
    /// <summary>Xbox controller on the input side: buttons, sticks, triggers and two motors. It has no gyro, touchpad and lightbar.</summary>
    public class XboxDevice : DS4Device
    {
        private const int ReportInterval = 4; // ms between reports while nothing changes
        private const int LostAfter = 500; // ms without an answer
        private const int BatteryInterval = 30000, RumbleRefresh = 4000;

        private readonly XusbDevice pad;
        private readonly AutoResetEvent rumbleChanged = new(false);
        private volatile int motors; // heavy << 8 | light
        private volatile bool stopOutput;

        public override event ReportHandler<EventArgs> Report = null;
        public override event EventHandler BatteryChanged;

        public XboxDevice(XusbDevice pad) : base(pad, pad.Description)
        {
            this.pad = pad;
            synced = true;
            runCalib = false;
        }

        public bool HasShare => pad.HasShare;

        public override void PostInit()
        {
            conType = pad.Connection;
            Mac = pad.Serial;
            deviceType = InputDeviceType.Xbox;
            gyroMouseSensSettings = new GyroMouseSens();
            inputReport = [];
            outputReport = [];
            warnInterval = conType == ConnectionType.BT ? WARN_INTERVAL_BT : WARN_INTERVAL_USB;
            battery = pad.ReadBattery() ?? 100;
        }

        public override bool IsAlive() => synced;

        public override void RefreshCalibration()
        {
        }

        public override bool DisconnectBT(bool callRemoval = false)
        {
            if (conType != ConnectionType.BT) return false;
            StopOutputUpdate();
            pad.PowerOff();
            return base.DisconnectBT(callRemoval);
        }

        public override bool DisconnectDongle(bool remove = false) => false;

        public override void StartUpdate()
        {
            if (ds4Input != null) return;
            ds4Output = new Thread(SendOutput) { Name = "Xbox Output thread: " + Mac, IsBackground = true };
            ds4Output.Start();
            ds4Input = new Thread(ReadInput) { Name = "Xbox Input thread: " + Mac, IsBackground = true, Priority = ThreadPriority.AboveNormal };
            ds4Input.Start();
        }

        protected override void StopOutputUpdate()
        {
            lock (exitLocker)
            {
                stopOutput = true;
                rumbleChanged.Set();
                if (ds4Output != null && ds4Output != Thread.CurrentThread) ds4Output.Join();
            }
        }

        private void ReadInput()
        {
            Debouncer = SetupDebouncer();
            firstActive = lastActive = DateTime.UtcNow;
            var delays = new Queue<double>(21);
            double delaySum = 0;
            long last = Stopwatch.GetTimestamp();
            uint packet = 0;
            standbySw.Start();

            while (!exitInputThread)
            {
                // Set only while waiting: HaltReportingRunAction relies on it
                readWaitEv.Set();
                XusbState state = default;
                bool lost = false;
                while (!exitInputThread)
                {
                    Thread.Sleep(1);
                    double passed = Stopwatch.GetElapsedTime(last).TotalMilliseconds;
                    if (pad.TryRead(out state))
                    {
                        if (state.Packet != packet || passed >= ReportInterval) break;
                    }
                    else if (passed >= LostAfter)
                    {
                        lost = true;
                        break;
                    }
                }
                if (exitInputThread) break;
                if (lost)
                {
                    exitInputThread = true;
                    readWaitEv.Reset();
                    StopOutputUpdate();
                    isDisconnecting = true;
                    RunRemoval();
                    break;
                }
                readWaitEv.Wait();
                readWaitEv.Reset();

                packet = state.Packet;
                long now = Stopwatch.GetTimestamp();
                lastTimeElapsedDouble = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                lastTimeElapsed = (long)lastTimeElapsedDouble;
                last = now;
                if (delays.Count == 20) delaySum -= delays.Dequeue();
                delays.Enqueue(lastTimeElapsedDouble);
                delaySum += lastTimeElapsedDouble;
                Latency = delaySum / delays.Count;

                utcNow = DateTime.UtcNow;
                state.CopyTo(cState);
                cState.PacketCounter = pState.PacketCounter + 1;
                cState.ReportTimeStamp = utcNow;
                cState.Battery = (byte)battery;
                cState.elapsedTime = lastTimeElapsedDouble * 0.001;
                cState.totalMicroSec = pState.totalMicroSec + (uint)(lastTimeElapsedDouble * 1000);
                cState.ds4Timestamp = (ushort)(cState.totalMicroSec * 3 / 16);

                if (IdleTooLong())
                {
                    AppLogger.LogToGui(Mac + " disconnecting due to idle disconnect", false);
                    if (DisconnectBT(true)) break;
                }

                if (fireReport) Report?.Invoke(this, EventArgs.Empty);
                PrepareRumble();
                cState.CopyTo(pState);
                if (hasInputEvts) RunQueuedEvents();
            }

            timeoutExecuted = true;
        }

        private bool IdleTooLong()
        {
            idleInput = idleTimeout > 0 && !isRemoved && isDS4Idle();
            if (!idleInput) lastActive = utcNow;
            return idleInput && conType == ConnectionType.BT && utcNow >= lastActive + TimeSpan.FromSeconds(idleTimeout);
        }

        private void PrepareRumble()
        {
            MergeStates();
            currentHap.dirty = false;
            int wanted = currentHap.rumbleState.RumbleMotorStrengthLeftHeavySlow << 8 | currentHap.rumbleState.RumbleMotorStrengthRightLightFast;
            if (wanted == motors) return;
            motors = wanted;
            rumbleChanged.Set();
        }

        // Has its own thread and handle: over Bluetooth a command may take as long as several reports.
        // Only the latest strength is sent, so a slow link does not gather a queue.
        private void SendOutput()
        {
            int sent = 0;
            long checkedBattery = Environment.TickCount64;
            while (!stopOutput)
            {
                bool changed = rumbleChanged.WaitOne(sent == 0 ? BatteryInterval : RumbleRefresh);
                if (stopOutput) break;
                int wanted = motors;
                if (!changed || wanted != sent)
                {
                    if ((wanted | sent) != 0) pad.Vibrate((byte)(wanted >> 8), (byte)wanted);
                    sent = wanted;
                }
                if (Environment.TickCount64 - checkedBattery < BatteryInterval) continue;
                checkedBattery = Environment.TickCount64;
                int charge = pad.ReadBattery() ?? 100;
                if (charge == battery) continue;
                battery = charge;
                BatteryChanged?.Invoke(this, EventArgs.Empty);
            }
            pad.Vibrate(0, 0);
        }
    }
}
