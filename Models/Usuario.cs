using System.ComponentModel.DataAnnotations;

namespace Wamani.Reservas.Models
{
    // Usuario que puede entrar al sistema (un socio).
    public class Usuario
    {
        public int Id { get; set; }

        [Required, MaxLength(80)]
        [Display(Name = "Nombre")]
        public string Nombre { get; set; } = "";

        // Con esto inicia sesión (se guarda en minúscula, sin espacios)
        [Required, MaxLength(40)]
        [Display(Name = "Usuario (para entrar)")]
        public string NombreUsuario { get; set; } = "";

        public string PasswordHash { get; set; } = "";

        [Display(Name = "Activo")]
        public bool Activo { get; set; } = true;

        // ---------- Acceso SOLO a las travesías con Canuto ----------
        //
        // Es el usuario de Canuto Trekking. Ve TODO lo de "Travesías con Canuto"
        // (las nueve pantallas, costos incluidos) y NADA del resto del sistema:
        // ni la caja de Wamani, ni sus reservas, ni sus excursiones.
        // No edita: mira. El candado está en Program.cs.
        [Display(Name = "Sólo las travesías con Canuto")]
        public bool SoloTravesias { get; set; }

        // ---------- Acceso limitado a UNA excursión ----------
        //
        // Vacío = socio de Wamani, ve todo el sistema (es lo de siempre).
        // Con una excursión elegida = colaborador de afuera: entra SÓLO a esa travesía y
        // no puede ver ni la plata de la empresa ni los precios de las demás excursiones.
        //
        // El candado no está en esta marca sino en Program.cs: para estos usuarios el
        // sistema bloquea TODO y habilita nada más que un puñado de pantallas, siempre
        // atadas a esta excursión. Lo que no está en esa lista, no entra.
        // Los números de las excursiones que puede ver, separados por coma ("13,15,16").
        // Vacío = socio de Wamani. Se guarda así y no en una tabla aparte porque son unos
        // pocos números por usuario y no hace falta más.
        [MaxLength(200)]
        [Display(Name = "Excursiones que puede ver")]
        public string? ExcursionesPermitidas { get; set; }

        public List<int> IdsPermitidos() =>
            string.IsNullOrWhiteSpace(ExcursionesPermitidas)
                ? new List<int>()
                : ExcursionesPermitidas
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(x => int.TryParse(x, out var n) ? n : 0)
                    .Where(n => n > 0).Distinct().ToList();

        public bool EsLimitado => IdsPermitidos().Count > 0;
    }
}
