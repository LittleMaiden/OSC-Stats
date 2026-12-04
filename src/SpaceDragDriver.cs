using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using Valve.VR;

namespace OscStats
{
    // SteamVR Input identifies the hand. The server driver measures its movement in raw tracking space.
    sealed class SpaceDragDriver : IDisposable
    {
        const string PipeName = "OscStatsSpaceDrag";
        const int ProtocolVersion = 2;
        const int TimeoutMs = 75;
        readonly byte[] request = new byte[88], response = new byte[32];
        NamedPipeClientStream pipe;

        public bool Sample(uint device, double sensitivity, double[] controllerToRoomRaw, double[] delta, out bool tracked)
        {
            tracked = false;
            Array.Clear(delta, 0, delta.Length);
            try
            {
                if (pipe == null)
                {
                    pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    pipe.Connect(0);
                    pipe.ReadMode = PipeTransmissionMode.Message;
                }
                BitConverter.GetBytes(ProtocolVersion).CopyTo(request, 0);
                BitConverter.GetBytes(device).CopyTo(request, 4);
                // Apply the gain here so installed drivers with a lower limit can still provide full-range drag.
                BitConverter.GetBytes(1.0).CopyTo(request, 8);
                if (controllerToRoomRaw != null)
                    for (int component = 0; component < 9; component++)
                        BitConverter.GetBytes(controllerToRoomRaw[component]).CopyTo(request, 16 + component * 8);

                if (pipe.WriteAsync(request, 0, request.Length).Wait(TimeoutMs))
                {
                    var read = pipe.ReadAsync(response, 0, response.Length);
                    if (read.Wait(TimeoutMs) && read.Result == response.Length && pipe.IsMessageComplete &&
                        BitConverter.ToInt32(response, 0) == ProtocolVersion)
                    {
                        tracked = BitConverter.ToInt32(response, 4) == 1;
                        for (int axis = 0; axis < 3; axis++)
                            delta[axis] = BitConverter.ToDouble(response, 8 + axis * 8) * sensitivity;
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is TimeoutException || e is AggregateException || e is UnauthorizedAccessException))
                    throw;
            }
            Dispose();
            return false;
        }

        public void Dispose()
        {
            if (pipe == null) return;
            pipe.Dispose();
            pipe = null;
        }

        const string DriverDll = @"bin\win64\driver_oscstats.dll";
        static readonly string DriverDirectory = SteamVrDriverInstall.DirectoryFor("oscstats");

        public static bool Installed
        {
            get
            {
                return File.Exists(Path.Combine(DriverDirectory, DriverDll)) &&
                       File.Exists(Path.Combine(DriverDirectory, SteamVrDriverInstall.Manifest));
            }
        }

        public static string Install()
        {
            try
            {
                string vrpathreg = SteamVrDriverInstall.RegistrationTool(OpenVR.RuntimePath());
                if (vrpathreg == null)
                    return "Install SteamVR before installing the Space Drag driver.";

                byte[] dll = ReadPayload("driver_oscstats.dll");
                byte[] manifest = ReadPayload(SteamVrDriverInstall.Manifest);
                if (dll == null || manifest == null) return "This build is missing the Space Drag driver.";
                string dllPath = Path.Combine(DriverDirectory, DriverDll);
                if (File.Exists(dllPath) && !File.ReadAllBytes(dllPath).SequenceEqual(dll) && ProcessUtil.IsRunning("vrserver"))
                    return "Exit SteamVR, then install the updated Space Drag driver.";

                SteamVrDriverInstall.InstallFile(dllPath, dll);
                SteamVrDriverInstall.InstallFile(Path.Combine(DriverDirectory, SteamVrDriverInstall.Manifest), manifest);
                return SteamVrDriverInstall.Register(vrpathreg, DriverDirectory);
            }
            catch (Exception e) { return e.Message; }
        }

        static byte[] ReadPayload(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("OscStats.driver." + name))
            {
                if (stream == null) return null;
                using (MemoryStream data = new MemoryStream())
                {
                    stream.CopyTo(data);
                    return data.ToArray();
                }
            }
        }

    }
}
