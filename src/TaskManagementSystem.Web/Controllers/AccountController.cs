using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TaskManagementSystem.Infrastructure.Identity;
using TaskManagementSystem.Web.Models;

namespace TaskManagementSystem.Web.Controllers;

public sealed class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ILogger<AccountController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _logger = logger;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("AuthEndpoints")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login([Bind("Email,Password,ReturnUrl")] LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user is null)
        {
            _logger.LogWarning("SecurityEvent=LoginFailed Reason=UnknownUser RemoteIp={RemoteIp}", HttpContext.Connection.RemoteIpAddress?.ToString());
            model.ErrorBanner = "Invalid email or password. Please check your credentials and try again.";
            return View(model);
        }

        // Verify password before revealing account deactivation to avoid unauthenticated email enumeration
        var passwordCheck = await _signInManager.CheckPasswordSignInAsync(user, model.Password, lockoutOnFailure: true);

        if (passwordCheck.IsLockedOut)
        {
            _logger.LogWarning("SecurityEvent=LoginLockedOut UserId={UserId} RemoteIp={RemoteIp}", user.Id, HttpContext.Connection.RemoteIpAddress?.ToString());
            model.ErrorBanner = "Your account is temporarily locked due to multiple failed login attempts. Please try again in 5 minutes.";
            return View(model);
        }

        if (!passwordCheck.Succeeded)
        {
            _logger.LogWarning("SecurityEvent=LoginFailed Reason=InvalidCredentials UserId={UserId} RemoteIp={RemoteIp}", user.Id, HttpContext.Connection.RemoteIpAddress?.ToString());
            model.ErrorBanner = "Invalid email or password. Please check your credentials and try again.";
            return View(model);
        }

        // FR-AUTH-03: Block deactivated users before issuing any session cookie
        if (!user.IsActive)
        {
            _logger.LogWarning("SecurityEvent=LoginBlockedDeactivated UserId={UserId} RemoteIp={RemoteIp}", user.Id, HttpContext.Connection.RemoteIpAddress?.ToString());
            model.ErrorBanner = "Your account has been deactivated. Contact an administrator to restore access.";
            return View(model);
        }

        await _signInManager.SignInAsync(user, isPersistent: false);
        _logger.LogInformation("SecurityEvent=LoginSucceeded UserId={UserId} RemoteIp={RemoteIp}", user.Id, HttpContext.Connection.RemoteIpAddress?.ToString());

        if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
        {
            return LocalRedirect(model.ReturnUrl);
        }

        return RedirectToAction("Index", "Dashboard");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        return View(new RegisterViewModel());
    }

    // FR-AUTH-01 & FR-RBAC-05: Strict [Bind] prevents role overposting; User role assigned server-side; immediate sign-in
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("AuthEndpoints")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register([Bind("FullName,Email,Password,ConfirmPassword")] RegisterViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            model.ViewState = "validation";
            return View(model);
        }

        var email = model.Email.Trim();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = model.FullName.Trim(),
            IsActive = true
        };

        var createResult = await _userManager.CreateAsync(user, model.Password);
        if (!createResult.Succeeded)
        {
            foreach (var error in createResult.Errors)
            {
                if (error.Code.Contains("Email", StringComparison.OrdinalIgnoreCase)
                    || error.Code.Contains("UserName", StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError(nameof(model.Email), error.Description);
                }
                else
                {
                    ModelState.AddModelError(nameof(model.Password), error.Description);
                }
            }
            model.ViewState = "validation";
            return View(model);
        }

        var roleResult = await _userManager.AddToRoleAsync(user, IdentityUserService.UserRole);
        if (!roleResult.Succeeded)
        {
            await _userManager.DeleteAsync(user);
            ModelState.AddModelError(string.Empty, "Unable to complete registration. Please try again.");
            model.ViewState = "validation";
            return View(model);
        }

        await _signInManager.SignInAsync(user, isPersistent: false);
        _logger.LogInformation("SecurityEvent=UserRegistered UserId={UserId} RemoteIp={RemoteIp}", user.Id, HttpContext.Connection.RemoteIpAddress?.ToString());

        return RedirectToAction("Index", "Dashboard");
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        var userId = _userManager.GetUserId(User);
        await _signInManager.SignOutAsync();
        _logger.LogInformation("SecurityEvent=UserLoggedOut UserId={UserId}", userId);
        return RedirectToAction(nameof(Login));
    }
}
