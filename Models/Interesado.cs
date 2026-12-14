using System;
using System.ComponentModel.DataAnnotations;

namespace Wamani.Reservas.Models
{
    // Gente que consultó y todavía no reservó, casi siempre viajando sola.
    // Lo que se carga es la REGIÓN que quiere conocer y el rango de fechas en
    // que puede viajar. Cuando dos (o más) coinciden en región y las fechas se
    // pisan, suena la campanita para poder unirlos y armar la salida.
    // La excursión es opcional: sólo si la persona ya sabe cuál quiere.
    public class Interesado
    {
        // Las cuatro regiones de Jujuy. El orden es el que se ve en el combo.
        public static readonly string[] Regiones = { "Quebrada", "Yungas", "Puna", "Valles" };

        public int Id { get; set; }

        [Required(ErrorMessage = "Poné el nombre")]
        [MaxLength(160)]
        [Display(Name = "Nombre")]
        public string Nombre { get; set; } = "";

        [MaxLength(40)]
        [Display(Name = "Teléfono")]
        public string? Telefono { get; set; }

        [Required(ErrorMessage = "Elegí una región")]
        [MaxLength(20)]
        [Display(Name = "Región que quiere conocer")]
        public string Region { get; set; } = "Quebrada";

        [Display(Name = "Excursión (si ya sabe cuál)")]
        public int? ExcursionId { get; set; }

        [MaxLength(120)]
        public string Excursion { get; set; } = "";   // snapshot del nombre

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Fecha desde")]
        public DateTime FechaDesde { get; set; } = DateTime.Today;

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Fecha hasta")]
        public DateTime FechaHasta { get; set; } = DateTime.Today;

        public DateTime CreadoEl { get; set; } = DateTime.Now;
    }
}
