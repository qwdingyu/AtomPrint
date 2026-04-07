using Microsoft.AspNetCore.Mvc;
using ZL.Print.WebAgent.Models;

namespace ZL.Print.WebAgent.Controllers
{
    /// <summary>
    /// Exposes a tiny capability contract so SDK/client can detect
    /// Simple vs Enterprise runtime and avoid calling unsupported APIs.
    /// </summary>
    [ApiController]
    [Route("api/capabilities")]
    public class CapabilitiesController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            var data = new
            {
                edition = "Standard",
                agent = "SimpleAgent",
                features = new
                {
                    printText = true,
                    printPdf = true,
                    printTemplate = true,
                    printImage = true,
                    jobStatus = true,
                    diagnostics = false,
                    ioTrigger = false,
                    modbus = false,
                    webhook = false,
                    dispatchQueue = false,
                    telemetry = false
                },
                printing = new
                {
                    supportedTypes = new[] { "tcp", "file", "usb", "serial", "com" },
                    supportedProtocols = new[] { "ZPL", "TSPL", "ESC/POS" },
                    defaultType = "tcp",
                    defaultProtocol = "ZPL"
                },
                sdk = new
                {
                    path = "/atomprint-sdk.js",
                    quickStartPage = "/",
                    quickModePage = "/quick"
                }
            };

            return Ok(ApiResult<object>.Ok(data));
        }
    }
}
