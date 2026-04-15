// Anil Prajapati - 2026-04-15
using Microsoft.AspNetCore.Mvc;

namespace RtspStreamer.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
