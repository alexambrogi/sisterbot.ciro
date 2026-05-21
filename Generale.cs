using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SisterBot.Ciro;

public class Generale
{
    public enum StatoRichiesta : byte
    {
        DaFare = 0,
        InCorso = 1,
        Fatto = 2,
        Errore = 3,
        InCaricamento = 99
    }

    public enum TipoServizio : byte
    {
        EsistenzaCatasto = 0,
        IspezioneCatastale = 1,
        VisuraCatastaleUfficiale = 2,
        VisuraCatastaleEasy = 3,
        IspezioneIpotecaria = 4,
        RicorrenzeTelefonicheCiro = 10,
        DecessiCiro = 11
    }

    public class ToAzSupportCatasti
    {
        public string CodiceFiscale { get; set; } = string.Empty;
        public int IdRichiesta { get; set; }
        public string RIGA { get; set; } = string.Empty;
        public string Nome { get; set; } = string.Empty;
        public int idAffido { get; set; }
        public long ID_DATI_RICHIESTE { get; set; } // ID richiesta di sisterbot
    }
}
