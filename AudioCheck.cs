using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PortMonitor
{
    internal static class AudioCheck
    {
        internal sealed record Jack(string EndpointId, uint Number, bool Connected, bool? SupportsDetection);

        public static int Run()
        {
            try
            {
                var jacks = Scan(Console.WriteLine);
                if (jacks.Count == 0)
                    Console.WriteLine("No 3.5 mm jack details were exposed through playback endpoint topology.");
                return 0;
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Could not read Windows audio endpoints. {error.Message}");
                return 1;
            }
        }

        internal static List<Jack> Scan(Action<string> diagnostic = null)
        {
            var jacks = new List<Jack>();
            AudioEnumerator enumerator = null;
            AudioCollection endpoints = null;
            try
            {
                var classId = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
                enumerator = (AudioEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(classId, throwOnError: true));
                enumerator.EnumAudioEndpoints(0, 0xF, out endpoints); // Playback endpoints in all states.
                endpoints.GetCount(out uint count);
                if (count == 0)
                    diagnostic?.Invoke("Windows reported no playback endpoints.");

                for (uint index = 0; index < count; index++)
                {
                    endpoints.Item(index, out AudioEndpoint endpoint);
                    try
                    {
                        endpoint.GetId(out string id);
                        endpoint.GetState(out uint state);
                        string status = state switch
                        {
                            1 => "Active",
                            2 => "Disabled",
                            4 => "Not present",
                            8 => "Unplugged",
                            _ => $"Unknown ({state})"
                        };
                        diagnostic?.Invoke($"{status,-12} {id}");
                        if (state is 1 or 8)
                            ReadJacks(endpoint, id, jacks, diagnostic);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(endpoint);
                    }
                }
                return jacks;
            }
            finally
            {
                if (endpoints != null)
                    Marshal.ReleaseComObject(endpoints);
                if (enumerator != null)
                    Marshal.ReleaseComObject(enumerator);
            }
        }

        private static void ReadJacks(AudioEndpoint endpoint, string id, List<Jack> readings, Action<string> diagnostic)
        {
            object topology = null;
            Connector connector = null;
            Connector adapter = null;
            object jackInfo = null;
            object capabilities = null;
            try
            {
                Guid topologyId = typeof(DeviceTopology).GUID;
                endpoint.Activate(ref topologyId, 23, IntPtr.Zero, out topology);
                var deviceTopology = (DeviceTopology)topology;
                deviceTopology.GetConnectorCount(out uint connectors);
                // The endpoint's first connector links it to the audio adapter.
                if (connectors == 0)
                    return;
                deviceTopology.GetConnector(0, out connector);
                connector.GetConnectedTo(out adapter);
                var part = (TopologyPart)adapter;

                Guid jackId = typeof(JackDescription).GUID;
                if (part.Activate(23, ref jackId, out jackInfo) < 0 || jackInfo is not JackDescription jacks)
                    return;
                Guid capabilitiesId = typeof(JackDescription2).GUID;
                part.Activate(23, ref capabilitiesId, out capabilities);

                jacks.GetJackCount(out uint count);
                for (uint index = 0; index < count; index++)
                {
                    if (jacks.GetJackDescription(index, out JackDetails details) < 0 || details.ConnectionType != 1)
                        continue;

                    bool? supportsDetection = null;
                    if (capabilities is JackDescription2 extended &&
                        extended.GetJackDescription2(index, out JackDetails2 extra) >= 0)
                        supportsDetection = (extra.Capabilities & 1) != 0;

                    var jack = new Jack(id, index + 1, details.IsConnected != 0, supportsDetection);
                    readings.Add(jack);
                    string state = jack.Connected ? "Connected" : "Disconnected";
                    string detection = supportsDetection switch { true => "supported", false => "unsupported", null => "unknown" };
                    diagnostic?.Invoke($"  3.5 mm jack {jack.Number}: {state} (presence detection {detection}) {id}");
                }
            }
            catch (UnauthorizedAccessException)
            {
                diagnostic?.Invoke($"  Jack topology access denied for {id}");
            }
            catch (Exception error) when (error is COMException or InvalidCastException)
            {
                // Some endpoints have no physical connector or expose no jack properties.
            }
            finally
            {
                foreach (object comObject in new[] { capabilities, jackInfo, adapter, connector, topology })
                {
                    if (comObject != null)
                        Marshal.ReleaseComObject(comObject);
                }
            }
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface AudioEnumerator
        {
            void EnumAudioEndpoints(int flow, uint stateMask, out AudioCollection endpoints);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface AudioCollection
        {
            void GetCount(out uint count);
            void Item(uint index, out AudioEndpoint endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface AudioEndpoint
        {
            // Preserve the native method order even though the probe only calls GetId and GetState.
            void Activate(ref Guid interfaceId, uint context, IntPtr activationParameters,
                [MarshalAs(UnmanagedType.IUnknown)] out object result);
            void OpenPropertyStore();
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out uint state);
        }

        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface DeviceTopology
        {
            void GetConnectorCount(out uint count);
            void GetConnector(uint index, out Connector connector);
        }

        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface Connector
        {
            // Unused methods reserve their COM vtable slots.
            void GetConnectorType();
            void GetDataFlow();
            void ConnectTo();
            void Disconnect();
            void IsConnected();
            void GetConnectedTo(out Connector connector);
        }

        [ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface TopologyPart
        {
            void GetName();
            void GetLocalId();
            void GetGlobalId();
            void GetPartType();
            void GetSubType();
            void GetControlInterfaceCount();
            void GetControlInterface();
            void EnumPartsIncoming();
            void EnumPartsOutgoing();
            void GetTopologyObject();
            [PreserveSig]
            int Activate(uint context, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [ComImport, Guid("4509F757-2D46-4637-8E62-CE7DB944F57B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface JackDescription
        {
            void GetJackCount(out uint count);
            [PreserveSig]
            int GetJackDescription(uint index, out JackDetails details);
        }

        [ComImport, Guid("478F3A9B-E0C9-4827-9228-6F5505FFE76A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface JackDescription2
        {
            [PreserveSig]
            int GetJackCount(out uint count);
            [PreserveSig]
            int GetJackDescription2(uint index, out JackDetails2 details);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JackDetails
        {
            public uint ChannelMapping, Color, ConnectionType, GeoLocation, GeneralLocation, PortConnection;
            public int IsConnected;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JackDetails2
        {
            public uint DeviceState, Capabilities;
        }
    }
}
