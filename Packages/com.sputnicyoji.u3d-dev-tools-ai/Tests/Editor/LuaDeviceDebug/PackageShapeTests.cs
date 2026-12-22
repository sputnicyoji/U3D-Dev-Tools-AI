using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Yoji.LuaDeviceDebug.Tests
{
    public sealed class PackageShapeTests
    {
        [Test]
        public void Constants_MatchDesign()
        {
            Assert.AreEqual("unity-lua-device-debug", LuaDeviceDebugPackage.ServiceId);
            Assert.AreEqual("LuaDeviceDebug", LuaDeviceDebugPackage.ServiceName);
            Assert.AreEqual(21894, LuaDeviceDebugPackage.DefaultPort);
            Assert.AreEqual("YojiLuaDeviceDebugRuntimeConfig", LuaDeviceDebugRuntimeConfig.ResourcesPath);
        }

        [Test]
        public void RuntimeConfig_ValidatesPortRange()
        {
            var method = typeof(LuaDeviceDebugRuntimeConfig).GetMethod(
                "ResolveRemotePort",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(LuaDeviceDebugRuntimeConfig) },
                null);

            Assert.IsNotNull(method);

            var config = ScriptableObject.CreateInstance<LuaDeviceDebugRuntimeConfig>();
            try
            {
                Assert.AreEqual(LuaDeviceDebugPackage.DefaultPort, (int)method.Invoke(null, new object[] { null }));

                config.RemotePort = 1024;
                Assert.AreEqual(1024, (int)method.Invoke(null, new object[] { config }));

                config.RemotePort = 1023;
                Assert.AreEqual(LuaDeviceDebugPackage.DefaultPort, (int)method.Invoke(null, new object[] { config }));

                config.RemotePort = 65535;
                Assert.AreEqual(65535, (int)method.Invoke(null, new object[] { config }));

                config.RemotePort = 65536;
                Assert.AreEqual(LuaDeviceDebugPackage.DefaultPort, (int)method.Invoke(null, new object[] { config }));
            }
            finally
            {
                Object.DestroyImmediate(config);
            }
        }

        [Test]
        public void ServerAssembly_IsMarkedAlwaysLinkAssembly()
        {
            var serverAssembly = typeof(LuaDeviceDebugServer).Assembly;
            Assert.IsTrue(
                serverAssembly.IsDefined(typeof(UnityEngine.Scripting.AlwaysLinkAssemblyAttribute), false),
                "Yoji.LuaDeviceDebug.Server must declare [assembly: AlwaysLinkAssembly] so IL2CPP preserves LuaDeviceDebugPlayerBootstrap.");
            var bootstrapType = serverAssembly.GetType("Yoji.LuaDeviceDebug.LuaDeviceDebugPlayerBootstrap", false);
            Assert.IsNotNull(bootstrapType, "Expected LuaDeviceDebugPlayerBootstrap in Yoji.LuaDeviceDebug.Server.");
        }

        [Test]
        public void ServerAsmdef_ExcludesWebGL()
        {
            var pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(LuaDeviceDebugPackage).Assembly);
            Assert.IsNotNull(pkgInfo, "Expected PackageInfo for Yoji.LuaDeviceDebug.Runtime.");
            var asmdefPath = Path.Combine(pkgInfo.resolvedPath, "Runtime", "LuaDeviceDebugServer", "Yoji.LuaDeviceDebug.Server.asmdef");
            Assert.IsTrue(File.Exists(asmdefPath), "Missing asmdef at " + asmdefPath);

            var doc = JObject.Parse(File.ReadAllText(asmdefPath));
            var excluded = doc["excludePlatforms"] as JArray;
            Assert.IsNotNull(excluded);
            CollectionAssert.Contains(excluded.Select(t => (string)t).ToArray(), "WebGL");
        }
    }
}
