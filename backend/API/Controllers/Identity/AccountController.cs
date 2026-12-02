using System.Net.Mail;
using API.DTO.v1.Models;
using API.DTO.v1.Models.Identity;
using Asp.Versioning;
using Domain.App.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers.Identity
{
    /// <summary>
    /// Controller for Login and Register.
    /// </summary>
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{version:apiVersion}/[controller]/[action]")]
    public class AccountController : ControllerBase
    {
        private readonly SignInManager<User> _signInManager;
        private readonly UserManager<User> _userManager;
        private readonly ILogger<AccountController> _logger;
        private readonly IConfiguration _configuration;

        /// <summary>
        /// Constructor of account controller.
        /// </summary>
        /// <param name="signInManager">Identity sign-in manager.</param>
        /// <param name="userManager">Identity user manager.</param>
        /// <param name="logger">Logger instance.</param>
        /// <param name="configuration">Application configuration.</param>
        public AccountController(SignInManager<User> signInManager, UserManager<User> userManager,
            ILogger<AccountController> logger, IConfiguration configuration)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _logger = logger;
            _configuration = configuration;
        }

        /// <summary>
        /// Logging in endpoint.
        /// </summary>
        /// <param name="dto">Login credentials.</param>
        /// <returns>JWT token response or error.</returns>
        [HttpPost]
        [Produces("application/json")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(Message), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(Message), StatusCodes.Status423Locked)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<JwtResponse>> Login([FromBody] Login dto)
        {
            var appUser = await _userManager.FindByEmailAsync(dto.Email);
            if (appUser == null)
            {
                _logger.LogWarning("WebApi login failed. User {User} not found", dto.Email);
                return Unauthorized(new Message("Invalid email or password."));
            }

            var result = await _signInManager.CheckPasswordSignInAsync(appUser, dto.Password, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                _logger.LogWarning("WebApi login blocked. User {User} is locked out", dto.Email);
                return StatusCode(StatusCodes.Status423Locked,
                    new Message("Account is temporarily locked due to multiple failed login attempts."));
            }

            if (result.Succeeded)
            {
                var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
                var jwt = Extensions.Base.IdentityExtensions.GenerateJwt(
                    claimsPrincipal.Claims,
                    _configuration["JWT:Key"]!,
                    _configuration["JWT:Issuer"]!,
                    _configuration["JWT:Issuer"]!,
                    DateTime.UtcNow.AddDays(_configuration.GetValue("JWT:ExpireDays", 7))
                );
                _logger.LogInformation("WebApi login succeeded. User {User}", dto.Email);
                return Ok(new JwtResponse
                {
                    Token = jwt,
                    Firstname = appUser.FirstName,
                    Lastname = appUser.LastName,
                });
            }

            _logger.LogWarning("WebApi login failed. User {User} - bad password", dto.Email);
            return Unauthorized(new Message("Invalid email or password."));
        }

        /// <summary>
        /// User registration endpoint.
        /// </summary>
        /// <param name="dto">Register dto object.</param>
        /// <returns>JWT, AppUser FirstName, AppUser LastName or Bad Request.</returns>
        [HttpPost]
        [Produces("application/json")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<JwtResponse>> Register([FromBody] Register dto)
        {
            try
            {
                _ = new MailAddress(dto.Email).Address;
            }
            catch (FormatException)
            {
                return BadRequest(new Message("Email is not valid."));
            }

            if (string.IsNullOrWhiteSpace(dto.Firstname) || string.IsNullOrWhiteSpace(dto.Lastname))
            {
                return BadRequest(new Message("First name and last name are required."));
            }

            if (dto.Password != dto.PasswordConfirmation)
            {
                return BadRequest(new Message("Passwords do not match."));
            }

            var existingUser = await _userManager.FindByEmailAsync(dto.Email);
            if (existingUser != null)
            {
                _logger.LogWarning("Registration attempt for existing user {User}", dto.Email);
                return BadRequest(new Message("Registration failed. Please check your details and try again."));
            }

            var appUser = new User
            {
                Email = dto.Email,
                UserName = dto.Email,
                FirstName = dto.Firstname,
                LastName = dto.Lastname,
                CreatedAt = DateTime.UtcNow
            };
            var result = await _userManager.CreateAsync(appUser, dto.Password);

            if (result.Succeeded)
            {
                _logger.LogInformation("User {Email} created a new account", appUser.Email);

                var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
                var jwt = Extensions.Base.IdentityExtensions.GenerateJwt(
                    claimsPrincipal.Claims,
                    _configuration["JWT:Key"]!,
                    _configuration["JWT:Issuer"]!,
                    _configuration["JWT:Issuer"]!,
                    DateTime.UtcNow.AddDays(_configuration.GetValue("JWT:ExpireDays", 7))
                );
                _logger.LogInformation("WebApi login after registration. User {User}", dto.Email);
                return Ok(new JwtResponse
                {
                    Token = jwt,
                    Firstname = appUser.FirstName,
                    Lastname = appUser.LastName,
                });
            }

            var errors = result.Errors.Select(error => error.Description).ToList();
            return BadRequest(new Message { Messages = errors });
        }
    }
}