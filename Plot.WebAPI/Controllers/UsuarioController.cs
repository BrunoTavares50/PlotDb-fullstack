using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Plot.WebAPI.DTO;
using Plot.WebAPI.Interfaces;
using Plot.WebAPI.Models;
using Plot.WebAPI.Services;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

[Route("api/[controller]")]
[ApiController]
public class UsuarioController : ControllerBase
{
    private readonly IUsuarioRepository _usuarioRepository;
    private readonly IImageService _imageService;

    public UsuarioController(IUsuarioRepository usuarioRepository, IImageService imageService)
    {
        _usuarioRepository = usuarioRepository;
        _imageService = imageService;
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Listar()
    {
        var usuarios = await _usuarioRepository.Listar();
        return Ok(usuarios.Select(UsuarioRespostaDTO.Converter));
    }

    [HttpGet("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> BuscarPorId(Guid id)
    {
        if (!PodeAcessar(id)) return Forbid();
        var usuario = await _usuarioRepository.BuscarPorId(id);
        return usuario is null ? NotFound() : Ok(UsuarioRespostaDTO.Converter(usuario));
    }

    [HttpPost]
    [AllowAnonymous]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Cadastrar([FromForm] UsuarioDTO dto)
    {
        var tipoUsuario = NormalizarTipoUsuario(dto.TipoUsuario);
        if (tipoUsuario is null)
            return BadRequest("TipoUsuario deve ser 'Admin' ou 'Usuario'.");

        if (dto.ArquivoImagem is not null && !_imageService.IsConfigured)
            return Problem("Configure as credenciais do Cloudinary para enviar imagens.", statusCode: 503);

        string? novaUrl = null;
        try
        {
            if (dto.ArquivoImagem is not null)
                novaUrl = await _imageService.UploadImagemAsync(dto.ArquivoImagem, ImageFolder.Usuarios);
        }
        catch (ArgumentException erro) { return BadRequest(erro.Message); }
        catch (HttpRequestException) { return Problem("Falha ao enviar foto ao Cloudinary.", statusCode: 502); }

        var usuario = new Usuario
        {
            Nome = dto.Nome,
            Email = dto.Email,
            Senha = dto.Senha,
            TipoUsuario = tipoUsuario,
            Ativo = dto.Ativo,
            FotoPerfil = novaUrl ?? (string.IsNullOrWhiteSpace(dto.FotoPerfil) ? null : dto.FotoPerfil)
        };

        try
        {
            await _usuarioRepository.Cadastrar(usuario);
        }
        catch (DbUpdateException erro)
        when (erro.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            if (novaUrl is not null) await _imageService.DeleteImageAsync(novaUrl);
            return Conflict("Já existe um usuário cadastrado com esse e-mail.");
        }
        catch
        {
            if (novaUrl is not null) await _imageService.DeleteImageAsync(novaUrl);
            throw;
        }

        return CreatedAtAction(nameof(BuscarPorId), new { id = usuario.IdUsuario }, UsuarioRespostaDTO.Converter(usuario));
    }

    [HttpPut("{id:guid}")]
    [Authorize]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Atualizar(Guid id, [FromForm] UsuarioAtualizacaoDTO dto)
    {
        if (!PodeAcessar(id)) return Forbid();
        var atual = await _usuarioRepository.BuscarPorId(id);
        if (atual is null) return NotFound();

        string tipoUsuario = atual.TipoUsuario;
        if (User.IsInRole("Admin") && !string.IsNullOrWhiteSpace(dto.TipoUsuario))
        {
            var normalizado = NormalizarTipoUsuario(dto.TipoUsuario);
            if (normalizado is null)
                return BadRequest("TipoUsuario deve ser 'Admin' ou 'Usuario'.");
            tipoUsuario = normalizado;
        }

        if (dto.ArquivoImagem is not null && !_imageService.IsConfigured)
            return Problem("Configure as credenciais do Cloudinary para enviar imagens.", statusCode: 503);

        string? novaUrl = null;
        try
        {
            if (dto.ArquivoImagem is not null)
                novaUrl = await _imageService.UploadImagemAsync(dto.ArquivoImagem, ImageFolder.Usuarios);
        }
        catch (ArgumentException erro) { return BadRequest(erro.Message); }
        catch (HttpRequestException) { return Problem("Falha ao enviar foto ao Cloudinary.", statusCode: 502); }

        var foto = novaUrl ?? (string.IsNullOrWhiteSpace(dto.FotoPerfil) ? atual.FotoPerfil : dto.FotoPerfil);

        try
        {
            await _usuarioRepository.Atualizar(id, new Usuario
            {
                Nome = dto.Nome,
                Email = dto.Email,
                Senha = dto.Senha ?? string.Empty,
                TipoUsuario = tipoUsuario,
                Ativo = User.IsInRole("Admin")
                ? dto.Ativo ?? atual.Ativo
                : atual.Ativo,
                FotoPerfil = foto
            });
        }
        catch (DbUpdateException erro)
        when (erro.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            if (novaUrl is not null) await _imageService.DeleteImageAsync(novaUrl);
            return Conflict("Já existe um usuário cadastrado com esse e-mail.");
        }
        catch
        {
            if (novaUrl is not null) await _imageService.DeleteImageAsync(novaUrl);
            throw;
        }

        if (!string.IsNullOrWhiteSpace(atual.FotoPerfil) && atual.FotoPerfil != foto)
            await _imageService.DeleteImageAsync(atual.FotoPerfil);

        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> Excluir(Guid id)
    {
        if (!PodeAcessar(id)) return Forbid();
        if (await _usuarioRepository.BuscarPorId(id) is null) return NotFound();
        await _usuarioRepository.Excluir(id);
        return NoContent();
    }

    private bool PodeAcessar(Guid id) => User.IsInRole("Admin")
        || (Guid.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var usuarioId) && usuarioId == id);

    private static string? NormalizarTipoUsuario(string? tipoUsuario)
    {
        if (string.IsNullOrWhiteSpace(tipoUsuario)) return "Usuario";
        if (string.Equals(tipoUsuario.Trim(), "Admin", StringComparison.OrdinalIgnoreCase)) return "Admin";
        if (string.Equals(tipoUsuario.Trim(), "Usuario", StringComparison.OrdinalIgnoreCase)) return "Usuario";
        return null;
    }
}
