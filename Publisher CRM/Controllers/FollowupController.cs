using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Publisher_CRM.Data;
using Publisher_CRM.Models;

namespace Publisher_CRM.Controllers
{
    public class FollowupController : Controller
    {
        private readonly ApplicationDbContext _context;

        public FollowupController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: /Followup/GetBySalesCall?salesCallId=5
        // Fetches follow-ups to display in the Sales Call Index side panel
        [HttpGet]
        public async Task<IActionResult> GetBySalesCall(int salesCallId)
        {
            if (salesCallId <= 0)
            {
                return BadRequest(new { success = false, message = "Invalid Sales Call ID." });
            }

            var followups = await _context.Followups
                .Where(f => f.SalesCallId == salesCallId)
                .OrderByDescending(f => f.Id)
                .ToListAsync();

            return Json(new { success = true, data = followups });
        }

        // POST: /Followup/Save
        // Saves a new follow-up from the Sales Call side panel (or other modules)
        [HttpPost]
        public async Task<IActionResult> Save([FromBody] Followup model)
        {
            if (model == null)
            {
                return BadRequest(new { success = false, message = "Invalid follow-up data." });
            }

            if (string.IsNullOrWhiteSpace(model.ModuleName))
            {
                model.ModuleName = "SalesCall";
            }

            if (!ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Validation failed.", errors = ModelState });
            }

            try
            {

                model.CreatedAt = DateTime.Now;
                model.CreatedBy = User.Identity?.Name ?? "System";
                _context.Followups.Add(model);
                await _context.SaveChangesAsync();

                return Json(new
                {
                    success = true,
                    message = "Follow-up saved successfully.",
                    data = model
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    success = false,
                    message = "Error saving follow-up.",
                    error = ex.Message
                });
            }
        }
    }
}