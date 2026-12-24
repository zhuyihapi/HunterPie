using HunterPie.Core.Client.Configuration;
using HunterPie.Core.Client.Configuration.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace HunterPie.Core.Tests;

[TestClass]
public class RenderingTests
{
    [TestMethod]
    public void NewSettingsAllowHardwareButSavedSoftwareIsRespected()
    {
        var client = new ClientConfig();
        Assert.AreEqual(RenderingStrategy.Hardware, client.Render.Value);
        JsonConvert.PopulateObject("""{"Render":"Software"}""", client);
        Assert.AreEqual(RenderingStrategy.Software, client.Render.Value);
    }
}
