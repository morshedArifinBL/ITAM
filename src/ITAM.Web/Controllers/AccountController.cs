using System.Text;
using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class AccountController : AppController
{
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IAuditService _audit;
    private readonly IAppEmailSender _email;
    private readonly AppDbContext _db;
    private readonly ILogger<AccountController> _log;

    public AccountController(SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users, IAuditService audit,
        IAppEmailSender email, AppDbContext db, ILogger<AccountController> log)
    {
        _signIn = signIn; _users = users; _audit = audit; _email = email; _db = db; _log = log;
    }

    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewBag.ReturnUrl = returnUrl;
        return View(new LoginVm());
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginVm model, string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        if (!ModelState.IsValid) return View(model);

        var user = await _users.FindByEmailAsync(model.Email.Trim());
        if (user == null || !user.IsActive)
        {
            await _audit.LogAsync(user == null ? "LoginFailed" : "LoginDenied", "Security", user?.Id, model.Email, userId: user?.Id, userName: model.Email);
            ModelState.AddModelError("", "Invalid email or password.");
            return View(model);
        }

        var result = await _signIn.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            user.LastLoginUtc = DateTime.UtcNow;
            await _users.UpdateAsync(user);
            await _audit.LogAsync("Login", "Security", user.Id, user.Email, userId: user.Id, userName: user.Email);
            return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction("Index", "Home");
        }
        if (result.IsLockedOut)
        {
            await _audit.LogAsync("AccountLockedOut", "Security", user.Id, user.Email, userId: user.Id, userName: user.Email);
            ModelState.AddModelError("", "Too many failed attempts. The account is locked for 15 minutes.");
            return View(model);
        }
        await _audit.LogAsync("LoginFailed", "Security", user.Id, user.Email, userId: user.Id, userName: user.Email);
        ModelState.AddModelError("", "Invalid email or password.");
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await _audit.LogAsync("Logout", "Security", null, User.Identity?.Name);
        await _signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    public IActionResult AccessDenied() => View();

    [AllowAnonymous, HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordVm());

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordVm model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _users.FindByEmailAsync(model.Email.Trim());
        if (user != null && user.IsActive)
        {
            var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await _users.GeneratePasswordResetTokenAsync(user)));
            var link = Url.Action(nameof(ResetPassword), "Account", new { email = user.Email, token }, Request.Scheme)!;
            if (_email.IsConfigured)
                await _email.SendAsync(user.Email!, "Reset your password", $"<p>Use the link below to choose a new password. It expires shortly.</p><p><a href=\"{System.Net.WebUtility.HtmlEncode(link)}\">Reset password</a></p>");
            else
                _log.LogWarning("Email is not configured. Password reset link for {Email}: {Link}", user.Email, link);
            await _audit.LogAsync("PasswordResetRequested", "Security", user.Id, user.Email, userId: user.Id, userName: user.Email);
        }
        return View("ForgotPasswordConfirmation");
    }

    [AllowAnonymous, HttpGet]
    public IActionResult ResetPassword(string? email, string? token)
    {
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(token)) return BadRequest("Invalid password reset link.");
        return View(new ResetPasswordVm { Email = email, Token = token });
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> ResetPassword(ResetPasswordVm model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _users.FindByEmailAsync(model.Email.Trim());
        if (user == null || !user.IsActive) return View("ResetPasswordConfirmation");
        string rawToken;
        try { rawToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(model.Token)); }
        catch (FormatException) { ModelState.AddModelError("", "The reset link is invalid or has expired."); return View(model); }
        var res = await _users.ResetPasswordAsync(user, rawToken, model.NewPassword);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Description);
            return View(model);
        }
        await _audit.LogAsync("PasswordReset", "Security", user.Id, user.Email, userId: user.Id, userName: user.Email);
        return View("ResetPasswordConfirmation");
    }

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var user = await _users.GetUserAsync(User);
        if (user == null) return Challenge();
        return View(await BuildProfileAsync(user));
    }

    private async Task<ProfileVm> BuildProfileAsync(ApplicationUser user)
    {
        var roles = await _users.GetRolesAsync(user);
        var teams = await _db.UserTeams.AsNoTracking().Where(t => t.UserId == user.Id).Select(t => t.Team.Name).ToListAsync();
        return new ProfileVm
        {
            Email = user.Email ?? "", FullName = user.FullName, EmployeeId = user.EmployeeId, Department = user.Department,
            Theme = user.ThemePreference, NotifyWarranty = user.NotifyWarranty, NotifyTransfers = user.NotifyTransfers,
            RolesText = string.Join(", ", roles.Select(AppRoles.Display)), TeamsText = teams.Count == 0 ? "—" : string.Join(", ", teams)
        };
    }

    [HttpPost]
    public async Task<IActionResult> Profile(ProfileVm model)
    {
        var user = await _users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (!ModelState.IsValid) { var fresh = await BuildProfileAsync(user); model.Email = fresh.Email; model.RolesText = fresh.RolesText; model.TeamsText = fresh.TeamsText; return View(model); }
        user.FullName = model.FullName.Trim();
        user.EmployeeId = string.IsNullOrWhiteSpace(model.EmployeeId) ? null : model.EmployeeId.Trim();
        user.Department = string.IsNullOrWhiteSpace(model.Department) ? null : model.Department.Trim();
        user.ThemePreference = model.Theme == "dark" ? "dark" : "light";
        user.NotifyWarranty = model.NotifyWarranty;
        user.NotifyTransfers = model.NotifyTransfers;
        await _users.UpdateAsync(user);
        await _signIn.RefreshSignInAsync(user);
        TempData.Success("Profile updated.");
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordVm());

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordVm model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _users.GetUserAsync(User);
        if (user == null) return Challenge();
        var res = await _users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Description);
            await _audit.LogAsync("PasswordChangeFailed", "Security", user.Id, user.Email);
            return View(model);
        }
        await _signIn.RefreshSignInAsync(user);
        await _audit.LogAsync("PasswordChanged", "Security", user.Id, user.Email);
        TempData.Success("Password changed.");
        return RedirectToAction(nameof(Profile));
    }

    /// <summary>Persists the theme choice to the user profile (called by the theme toggle).</summary>
    [HttpPost]
    public async Task<IActionResult> SetTheme([FromForm] string theme)
    {
        var user = await _users.GetUserAsync(User);
        if (user == null) return Unauthorized();
        user.ThemePreference = theme == "dark" ? "dark" : "light";
        await _users.UpdateAsync(user);
        await _signIn.RefreshSignInAsync(user);
        return Ok();
    }
}
