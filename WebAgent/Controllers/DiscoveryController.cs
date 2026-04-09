using Microsoft.AspNetCore.Mvc;
using ZL.Print.WebAgent.Services;
using ZL.Print.Services;
using ZL.Print.Contracts;
using ZL.Print.WebAgent.Attributes;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Operator", "Admin")]
    public class DiscoveryController : ControllerBase
    {
        private readonly DeviceDiscoveryService _discovery;

        public DiscoveryController(DeviceDiscoveryService discovery)
        {
            _discovery = discovery;
        }

        [HttpGet("printers")]
        public async Task<IActionResult> GetPrinters()
        {
            var network = await _discovery.DiscoverNetworkPrintersAsync();
            var usb = _discovery.DiscoverUsbPrinters();
            var serial = _discovery.DiscoverSerialPorts();
            
            return Ok(new { 
                Network = network,
                Usb = usb, 
                Serial = serial, 
                Note = "Network/USB/Serial discovery results." 
            });
        }

        [HttpGet("system")]
        public IActionResult GetSystemInfo()
        {
            return Ok(new {
                OS = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                Architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
                Framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                LocalTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            });
        }
    }
}
