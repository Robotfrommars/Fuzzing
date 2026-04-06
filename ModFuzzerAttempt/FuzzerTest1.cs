using System;
using System.IO;
using System.Linq;                  // fixes Contains on string[]
using System.Net.Sockets;
using System.Threading.Tasks;
using Terraria;
using Terraria.ModLoader;
using Terraria.IO;
using Terraria.WorldBuilding;
//This is a mod that will connect to a server that afl++ runs if it works
namespace FuzzerTest1
{
    public class FuzzSystem : ModSystem
    {
        private static Mod _mod;    // store instance reference, fixes CS0120

        public override void PostSetupContent()
        {
            _mod = Mod;

            if (!Environment.GetCommandLineArgs().Contains("--fuzz"))
                return;

            _mod.Logger.Info("Fuzz mode active");
            Task.Run(FuzzLoop);
        }

        private static async Task FuzzLoop()
        {
            var sockPath = "/tmp/terraria_fuzz";
            if (File.Exists(sockPath))
                File.Delete(sockPath);

            using var server = new Socket(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

            server.Bind(new UnixDomainSocketEndPoint(sockPath));
            server.Listen(1);

            _mod.Logger.Info($"Fuzzer listening on {sockPath}");

            while (true)
            {
                var client = await server.AcceptAsync();
                try
                {
                    await HandleClient(client);
                }
                catch (Exception ex)
                {
                    _mod.Logger.Error("Harness error: " + ex);
                }
                finally
                {
                    client.Dispose();
                }
            }
        }

        private static async Task HandleClient(Socket client)
        {
            var header = new byte[5];
            await ReceiveAll(client, header);

            int mode = header[0];
            int len = BitConverter.ToInt32(header, 1);

            if (len > 64 * 1024 * 1024)
            {
                await client.SendAsync(new byte[] { 2 });
                return;
            }

            var data = new byte[len];
            await ReceiveAll(client, data);

            byte result = 0;
            try
            {
                ResetState();

                var tmp = Path.GetTempFileName();
                try
                {
                    await File.WriteAllBytesAsync(tmp, data);

                    if (mode == 0)
                        LoadWorld(tmp);
                    else
                        LoadPlayer(tmp);
                }
                finally
                {
                    File.Delete(tmp);
                }
            }
            catch (Exception ex)
            {
                result = 1;
                await File.AppendAllTextAsync(
                    "fuzz_exceptions.log",
                    $"[{DateTime.Now}] mode={mode}\n{ex}\n---\n");
            }

            await client.SendAsync(new byte[] { result });
        }

        private static void LoadWorld(string path)
        {
            var data = new WorldFileData(path, false);
            Main.ActiveWorldFileData = data;
            WorldGen.clearWorld();
            WorldFile.LoadWorld(false);
        }

        private static void LoadPlayer(string path)
        {
            // Pass path string directly, not PlayerFileData
            Player.LoadPlayer(path, false);
        }

        private static void ResetState()
        {
            // Tilemap takes no arguments — it reads Main.maxTilesX/Y internally
            Main.tile = new Tilemap();

            for (int i = 0; i < Main.player.Length; i++)
                Main.player[i] = new Player();

            Main.ActiveWorldFileData = null;
            Main.worldName = "";
        }

        private static async Task ReceiveAll(Socket s, byte[] buf)
        {
            int received = 0;
            while (received < buf.Length)
            {
                int n = await s.ReceiveAsync(
                    buf.AsMemory(received),
                    SocketFlags.None);

                if (n == 0)
                    throw new EndOfStreamException("Client disconnected");

                received += n;
            }
        }
    }
}
