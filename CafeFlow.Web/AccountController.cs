using System.ComponentModel.DataAnnotations;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeFlow.Web;

public sealed class LoginInput
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
}
public sealed class UserInput
{
    [Required, EmailAddress, StringLength(160)] public string Email { get; set; } = "";
    [Required, StringLength(128, MinimumLength = 12)] public string Password { get; set; } = "";
    [StringLength(128)] public string? ConfirmPassword { get; set; }
    [Required] public string Role { get; set; } = "";
}
public sealed class ChangePasswordInput
{
    [Required, DataType(DataType.Password)] public string CurrentPassword { get; set; } = "";
    [Required, StringLength(128, MinimumLength = 12), DataType(DataType.Password)] public string NewPassword { get; set; } = "";
    [Required, Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match."), DataType(DataType.Password)] public string ConfirmPassword { get; set; } = "";
}

public class AccountController(SignInManager<IdentityUser> signIn, UserManager<IdentityUser> users, Store db) : Controller
{
    [AllowAnonymous, HttpGet] public IActionResult Login() => View(new LoginInput());

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginInput input, string? returnUrl)
    {
        if (ModelState.IsValid)
        {
            var result = await signIn.PasswordSignInAsync(input.Email.Trim(), input.Password, false, true);
            if (result.Succeeded) return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction("Index", "Home");
            ModelState.AddModelError("", result.IsLockedOut
                ? "This account is locked or disabled. Contact an administrator."
                : "Sign-in failed. Check your credentials or try again later.");
        }
        return View(input);
    }

    [Authorize, HttpPost]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous] public IActionResult Denied() { Response.StatusCode = 403; return View(); }

    [Authorize, HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordInput());

    [Authorize, HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordInput input)
    {
        if (!ModelState.IsValid) return View(input);
        var user = await users.GetUserAsync(User);
        if (user is null) return RedirectToAction(nameof(Login));
        var result = await users.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError("", error.Description);
            return View(input);
        }
        await signIn.RefreshSignInAsync(user);
        db.Add(new Audit { Actor = user.Id, Action = "Updated own account password" });
        await db.SaveChangesAsync();
        TempData["Success"] = "Password updated.";
        return RedirectToAction("Index", "Home");
    }

    [Authorize(Roles = Roles.Admin), HttpGet]
    public async Task<IActionResult> Users()
    {
        var rows = await users.Users.OrderBy(u => u.Email).ToListAsync();
        var view = new List<UserRow>();
        foreach (var row in rows)
        {
            var locked = row.LockoutEnd.HasValue && row.LockoutEnd.Value > DateTimeOffset.UtcNow;
            view.Add(new(row.Id, row.Email ?? row.UserName ?? row.Id, string.Join(", ", await users.GetRolesAsync(row)), locked));
        }
        return View(view);
    }

    [Authorize(Roles = Roles.Admin), HttpPost]
    public async Task<IActionResult> CreateUser(UserInput input)
    {
        if (!ModelState.IsValid || !Roles.All.Contains(input.Role))
        { TempData["Error"] = "Enter a valid email, password (12+ chars), and role."; return RedirectToAction(nameof(Users)); }
        if (!string.IsNullOrEmpty(input.ConfirmPassword) && input.ConfirmPassword != input.Password)
        { TempData["Error"] = "Passwords do not match."; return RedirectToAction(nameof(Users)); }
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new IdentityUser { UserName = input.Email.Trim(), Email = input.Email.Trim(), LockoutEnabled = true };
        var result = await users.CreateAsync(user, input.Password);
        if (result.Succeeded) result = await users.AddToRoleAsync(user, input.Role);
        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
        else
        {
            db.Add(new Audit { Actor = users.GetUserId(User)!, Action = $"Registered staff account {user.Id} as {input.Role}" });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            TempData["Success"] = "Staff account created.";
        }
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Roles = Roles.Admin), HttpPost]
    public async Task<IActionResult> ChangeRole(string id, string role)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null || !Roles.All.Contains(role) || id == users.GetUserId(User))
        { TempData["Error"] = "Select a valid role for another staff account."; return RedirectToAction(nameof(Users)); }
        await using var tx = await db.Database.BeginTransactionAsync();
        var existing = await users.GetRolesAsync(user);
        var result = await users.RemoveFromRolesAsync(user, existing);
        if (result.Succeeded) result = await users.AddToRoleAsync(user, role);
        if (result.Succeeded) result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
        else
        {
            db.Add(new Audit { Actor = users.GetUserId(User)!, Action = $"Changed role of {id} to {role}" });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            TempData["Success"] = "Role updated.";
        }
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Roles = Roles.Admin), HttpPost]
    public async Task<IActionResult> ResetPassword(string id, string newPassword)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null || string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 12)
        { TempData["Error"] = "Select a valid staff account and enter a password of at least 12 characters."; return RedirectToAction(nameof(Users)); }
        await using var tx = await db.Database.BeginTransactionAsync();
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, newPassword);
        if (result.Succeeded) result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
        else
        {
            db.Add(new Audit { Actor = users.GetUserId(User)!, Action = $"Reset password for staff account {id}" });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            TempData["Success"] = "Password reset and active sessions invalidated.";
        }
        return RedirectToAction(nameof(Users));
    }

    [Authorize(Roles = Roles.Admin), HttpPost]
    public async Task<IActionResult> ToggleLock(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null || id == users.GetUserId(User))
        { TempData["Error"] = "Select another staff account to lock or unlock."; return RedirectToAction(nameof(Users)); }
        var isLocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;
        var result = await users.SetLockoutEndDateAsync(user, isLocked ? null : DateTimeOffset.UtcNow.AddYears(100));
        if (result.Succeeded) result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded) TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
        else
        {
            db.Add(new Audit { Actor = users.GetUserId(User)!, Action = $"{(isLocked ? "Unlocked" : "Locked")} staff account {id}" });
            await db.SaveChangesAsync();
            TempData["Success"] = isLocked ? "Staff account unlocked." : "Staff account locked.";
        }
        return RedirectToAction(nameof(Users));
    }
}
public sealed record UserRow(string Id, string Email, string Role, bool Locked);
