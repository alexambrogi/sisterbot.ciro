using System.Data;
using Helper.Converters;
using IDatabase;
using SisterBot.CRUD.Models;
using SisterBot.CRUD.Repository.Interfaces;
using static SisterBot.Ciro.Generale;

namespace SisterBot.Ciro;

/// <summary>
/// Servizio background che sincronizza richieste e risultati tra azSupportDB e il repository interno (SISTERBOT).
/// <para>Viene eseguito periodicamente (loop in ExecuteAsync) per:</para>
/// <list type="bullet">
/// <item>Recuperare richieste da azSupportDB e inserirle in SISTERBOT (GetRichiesteISPCATAAndTransferToSister).</item>
/// <item>Trasferire i risultati dei controlli catastali da SISTERBOT ad azSupportDB (GetRichiesteISPCATAResultAndTransferToAZSupport).</item>
/// <item>Segnalare a azSupportDB i casi senza risultati (GetRichiesteISPCATAResultVOIDAndTransferToAZSupport).</item>
/// </list>
/// </summary>
/// <param name="logger">Logger generico per il servizio.</param>
/// <param name="repository">Repository SISTERBOT per operazioni CRUD sui modelli.</param>
/// <param name="azSupportDB">Istanza verso il database azSupportDB con metodi helper (IMethods like interface).</param>
    public class Worker(ILogger<Worker> logger, ISISTERBOTRepository repository, IInstance azSupportDB)
    : BackgroundService
{
    
    #region Private Fields
#if DEBUG
    // const string ISPCATAMail = "riccardo.finizio@azinfocollection.it";
    /// <summary>
    /// Indirizzo email usato per identificare le richieste di tipo ISPCATA/ISPEZIONE all'interno del flusso SISTERBOT.
    /// <para>In DEBUG può essere sovrascritto per testing locale.</para>
    /// </summary>
    private const string ISPCATAMail = "ISPCATASisterBot.Ciro@azinfocollection.it";
#else
    /// <summary>
    /// Indirizzo email usato per identificare le richieste di tipo ISPCATA/ISPEZIONE in ambiente di produzione.
    /// </summary>
    const string ISPCATAMail = "ISPCATASisterBot.Ciro@azinfocollection.it";
#endif

    #endregion Private Fields
    
    #region Protected Methods

    /// <summary>
    /// Loop principale del servizio background.
    /// <para>Periodicità: attende 3 secondi ad ogni iterazione.</para>
    /// <para>Per ogni iterazione esegue le seguenti operazioni in ordine:</para>
    /// <list type="number">
    /// <item>GetRichiesteISPCATAAndTransferToSister - sincronizza nuove richieste da azSupportDB verso SISTERBOT.</item>
    /// <item>GetRichiesteISPCATAResultAndTransferToAZSupport - trasferisce i risultati positivi a azSupportDB.</item>
    /// <item>GetRichiesteISPCATAResultVOIDAndTransferToAZSupport - registra i casi senza risultati su azSupportDB.</item>
    /// </list>
    /// <para>Tutte le eccezioni vengono loggate via <c>logger</c> per evitare che il loop si arresti.</para>
    /// </summary>
    /// <param name="stoppingToken">Token per segnalare la richiesta di cancellazione del servizio.</param>
    /// <returns>Task che rappresenta l'esecuzione asincrona del servizio.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("Worker running at: {time}", DateTimeOffset.Now);
            await Task.Delay(3000, stoppingToken);

            try
            {
                // Controllo se ci sono richieste da passare a Sister 
                await GetRichiesteISPCATAAndTransferToSister();

                // Controllo se ci sono richieste fatte con risultati da passare ad azSupportDB
                await GetRichiesteISPCATAResultAndTransferToAZSupport();

                // Controllo se ci sono richieste fatte SENZA risultati da passare ad azSupportDB
                await GetRichiesteISPCATAResultVOIDAndTransferToAZSupport();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An error occurred while executing the worker.");
            }
        }
    }

    #endregion Protected Methods

    #region Private Methods

    /// <summary>
    /// Recupera le richieste presenti in azSupportDB non ancora evase per i prodotti ISPCATA/ISPEZIONE
    /// con <c>options = 'INNOLVA'</c>, crea una richiesta aggregata nel repository SISTERBOT e crea le righe
    /// corrispondenti in <c>DATI_RICHIESTE</c>.
    /// <para>Per ogni riga trasferita viene aggiornato azSupportDB impostando <c>data_evasione = CURDATE()</c>.</para>
    /// <para>
    /// Effetti collaterali:
    /// - Inserisce una nuova RICHIESTE in repository.RICHIESTE.
    /// - Inserisce DATI_RICHIESTE per ogni id recuperato.
    /// - Aggiorna la tabella richieste in azSupportDB per marcare l'evasione.
    /// </para>
    /// <remarks>
    /// Gestisce eventuali eccezioni internamente e ritorna senza eccezioni al chiamante; i casi di errore vengono schedati tramite il repository (se presente).
    /// </remarks>
    /// </summary>
    /// <returns>Task completato al termine dell'operazione.</returns>
    private async Task GetRichiesteISPCATAAndTransferToSister()
    {
        Exception exception = null;

        var dt = azSupportDB.Methods.DataTable("""
                                               SELECT * 
                                               FROM richieste 
                                               WHERE (prodotto = 'ISPCATA' OR prodotto = 'ISPEZIONE') AND 
                                                options = 'INNOLVA' AND 
                                                DATA_EVASIONE IS NULL AND 
                                                NOT CHIAMANTE IS NULL
                                               """, null, ref exception);

        if (dt != null && dt.Rows.Count > 0)
        {
            var resRichiestaAsync = await repository.RICHIESTE.UpsertAsync(new RICHIESTE
            {
                DESCRIZIONE = "Ispezioni catastali SisterBot.Ciro",
                EMAIL = ISPCATAMail,
                STATO = (byte)StatoRichiesta.InCaricamento,
                DATA = DateTime.Now,
                ID_SERVIZIO = (byte)TipoServizio.IspezioneCatastale
            });

            if (!string.IsNullOrEmpty(resRichiestaAsync?.Exception) || resRichiestaAsync?.Item == null ||
                resRichiestaAsync.Item.ID_RICHIESTA == 0) return;

            foreach (DataRow row in dt.Rows)
            {
                var nIDRichiestaAZ = row.GetValue<int>("id");
                var resDatoRichiesto = await repository.DATI_RICHIESTE.UpsertAsync(new DATI_RICHIESTE
                {
                    ID_RICHIESTA = resRichiestaAsync.Item.ID_RICHIESTA,
                    CF_PIVA = row["codicefiscale"].ToString(),
                    STATO = 0,
                    CF_PIVA_VERIFICATA = true,
                    NTENTATIVO = 0,
                    VERIFICATO = true,
                    ALTRO1 = nIDRichiestaAZ.ToString(), // ID della richiesta in azSupportDB
                    ALTRO2 = row.GetValue<string>("chiamante") // ID dell'affido in azSupportDB
                });

                if (!string.IsNullOrEmpty(resRichiestaAsync.Exception) || resDatoRichiesto?.Item == null ||
                    resDatoRichiesto.Item.ID_DATI_RICHIESTE == 0)
                    return;
                // a questo punto aggiorno la richiesta in azSupportDB per indicare che è stata evasa
                var strUpdateAzRequest = """
                                         UPDATE richieste SET data_evasione = CURDATE() WHERE id = @IdRichiesta
                                         """;

                Exception ex = null;
                azSupportDB.Methods.ExecuteCommand(strUpdateAzRequest,
                    new List<SerializedDbParameter>
                    {
                        new("@IdRichiesta", SerializedDbParameter.SldDbType.Int32) { Value = nIDRichiestaAZ }
                    }, ref ex);
            }

            if (resRichiestaAsync.Item == null)
                return;

            resRichiestaAsync.Item.STATO = (byte)StatoRichiesta.DaFare;
            await repository.RICHIESTE.UpsertAsync(resRichiestaAsync.Item);
        }
    }

    /// <summary>
    /// Ottiene i risultati di ricerche catastali presenti nel repository SISTERBOT e li inserisce in azSupportDB.
    /// <para>Il metodo raggruppa le righe per tripla (CodFiscale, ALTRO1, ALTRO2) e costruisce il campo <c>RIGA</c>
    /// con informazioni aggiuntive sul conteggio di record per tipo di catasto nella stessa provincia.</para>
    /// <para>Dopo l'inserimento in azSupportDB aggiorna i DATI_RICHIESTE impostando <c>ALTRO2 = NULL</c>
    /// per evitare riprocessi delle stesse righe.</para>
    /// </summary>
    /// <returns>Task completato al termine dell'operazione.</returns>
    private async Task GetRichiesteISPCATAResultAndTransferToAZSupport()
    {
        var parameters = new List<SerializedDbParameter>
        {
            new("@STATO", SerializedDbParameter.SldDbType.Int16) { Value = (int)StatoRichiesta.Fatto },
            new("@MAIL", SerializedDbParameter.SldDbType.String) { Value = ISPCATAMail }
        };

        var strQuery = """
                       SELECT DS.COD_FISCALE, dr.ID_DATI_RICHIESTE, DIP.TIPO_CATASTO, DP.PROVINCIA, concat(DP.PROVINCIA, '|', DIP.TIPO_CATASTO,'|',DIP.TITOLARITA, '|',
                       DIP.UBICAZIONE, '|', DIP.FOGLIO, '|',DIP.PARTICELLA, '|',DIP.SUBANNO, 
                       '|', DIP.CLASSAMENTO, '|',DIP.CLASSE, '|',DIP.CONSISTENZA, '|',DIP.RENDITA, '|',DIP.PARTITA, '|', DIP.ALTRI_DATI, '|') as RIGA,
                       (case 
                       when LEN(DS.COD_FISCALE) = 16 then 
                       concat('F|', DS.COGNOME, '|', DS.NOME, '|', DS.DATA_NASCITA)
                       else
                       concat('G|', DS.DENOMINAZIONE)
                       end) as Nome,
                       dr.ALTRO1, DR.ALTRO2
                       FROM dbo.DATI_IMMOBILI_PROVINCIA DIP
                       INNER JOIN dbo.DATI_PROVINCIA DP ON DP.ID_DATI_PROVINCIA = DIP.ID_DATI_PROVINCIA
                       INNER JOIN dbo.DATI_SOGGETTI DS ON DS.ID_DATI_SOGGETTO = DP.ID_DATI_SOGGETTO
                       INNER join DATI_RICHIESTE dr on dr.ID_DATI_RICHIESTE = DS.ID_DATI_RICHIESTE 
                       WHERE DS.ID_DATI_RICHIESTE IN (SELECT DR.ID_DATI_RICHIESTE FROM DATI_RICHIESTE DR 
                       INNER JOIN RICHIESTE R ON DR.ID_RICHIESTA = R.ID_RICHIESTA
                       WHERE R.EMAIL = @MAIL AND R.STATO = @STATO AND DR.STATO = @STATO and 
                       DR.ALTRO1 IS NOT NULL AND LEN(DR.ALTRO1) > 0 AND DR.ALTRO2 IS NOT NULL AND LEN(DR.ALTRO2) > 0)
                       ORDER BY DR.ALTRO1, DIP.ID_DATI_IMMOBILE_PROVINCIA
                       """;

        var dt = repository.Commands.GetDataTableAsync(strQuery, parameters);
        if (dt == null || dt.Exception != null || dt.Result?.Rows.Count < 1)
            return;


        Dictionary<(string CodFiscale, string Altro1, string Altro2), List<DataRow>> codFiscRows = dt.Result
            .AsEnumerable()
            .GroupBy(row => (CodFiscale: row.Field<string>("COD_FISCALE"),
                Altro1: row.Field<string>("ALTRO1"),
                Altro2: row.Field<string>("ALTRO2")))
            .ToDictionary(g => g.Key, g => g.ToList());


        foreach (var row in codFiscRows)
        {
            var codFiscale = row.Key.CodFiscale;
            var altro1 = row.Key.Altro1;
            var altro2 = row.Key.Altro2;

            if (!int.TryParse(altro1, out var idRichiesta) || idRichiesta < 1)
                continue;

            if (!int.TryParse(altro2, out var idAffido) || idAffido < 1)
                continue;


            var dataRows = row.Value;

            string strRiga;

            var toAdd = new ToAzSupportCatasti
            {
                IdRichiesta = idRichiesta,
                idAffido = idAffido,
                CodiceFiscale = codFiscale
            };

            var idRichiesteAPI = dataRows
                .Select(row => row.Field<decimal>("ID_DATI_RICHIESTE"))
                .Distinct()
                .ToList();

            foreach (var dataRow in dataRows)
            {
                var strColonnaTipo = "TIPO_CATASTO";
                var totalFCount = dataRows.Count(row =>
                    row.Table.Columns.Contains(strColonnaTipo) &&
                    row[strColonnaTipo] != null &&
                    row[strColonnaTipo].ToString() == "F" &&
                    row["PROVINCIA"].ToString() == dataRow["PROVINCIA"].ToString());

                var totalTCount = dataRows.Count(row =>
                    row.Table.Columns.Contains(strColonnaTipo) &&
                    row[strColonnaTipo] != null &&
                    row[strColonnaTipo].ToString() == "T" &&
                    row["PROVINCIA"].ToString() == dataRow["PROVINCIA"].ToString());


                var Infos = $"|{totalFCount}|{totalTCount}";

                strRiga = dataRow.GetValue<string>("RIGA");

                if (strRiga != null)
                {
                    var nIndex = strRiga.IndexOf("|");
                    if (nIndex > -1)
                        try
                        {
                            var strSingle = strRiga.Insert(nIndex, Infos);

                            if (toAdd.RIGA.Length > 0)
                                toAdd.RIGA += "\n";

                            toAdd.RIGA += strSingle;

                            toAdd.Nome = dataRow.GetValue<string>("Nome");
                        }
                        catch (Exception ex)
                        {
                            // Se c'è una eccezione, non faccio inserire questa riga
                            var strError = ex.Message;
                            toAdd = null;
                            break;
                        }
                }
            }

            if (toAdd != null)
                try
                {
                    Exception ex = null;
                    var strADD = """
                                 INSERT INTO risultati_catasto_new (id_richiesta, user_id, affido, codicefiscale, 
                                                                    catasto_elenco, risultato_json, anagrafica_json,
                                                                    created_at, updated_at, catasto_negativo, catasto_positivo) 
                                 VALUES (@IdRichiesta, 1, @idAffido, @codiceFiscale, 'INNOLVA', @RIGA, @Nome, NOW(), NOW(), '', '')
                                 """;

                    azSupportDB.Methods.ExecuteCommand(strADD,
                        new List<SerializedDbParameter>
                        {
                            new("@IdRichiesta", SerializedDbParameter.SldDbType.Int32) { Value = toAdd.IdRichiesta },
                            new("@RIGA", SerializedDbParameter.SldDbType.String) { Value = toAdd.RIGA },
                            new("@Nome", SerializedDbParameter.SldDbType.String) { Value = toAdd.Nome },
                            new("@codiceFiscale", SerializedDbParameter.SldDbType.String)
                                { Value = toAdd.CodiceFiscale },
                            new("@idAffido", SerializedDbParameter.SldDbType.Int32) { Value = toAdd.idAffido }
                        }, ref ex);

                    if (ex == null)
                        // Devo togliere ALTRO2 ai dati richiesti per fare in modo che non vengano più presi in considerazione
                        await repository.Commands.ExecuteCommandAsync(
                            $"UPDATE DATI_RICHIESTE SET ALTRO2 = NULL WHERE ID_DATI_RICHIESTE IN ({string.Join(",", idRichiesteAPI)})");
                }
                catch (Exception i)
                {
                    var s = i.Message;
                }
        }
    }

    /// <summary>
    /// Gestisce i casi in cui non esistono corrispondenze (nessun DATI_SOGGETTI collegato) per righe marcate come concluse.
    /// <para>Per ogni record valido inserisce in azSupportDB una riga in <c>risultati_catasto_new</c> con la dicitura
    /// "Nessuna corrispondenza trovata" e imposta <c>ALTRO2 = NULL</c> per evitare riprocessi.</para>
    /// </summary>
    /// <returns>Task completato al termine dell'operazione.</returns>
    private async Task GetRichiesteISPCATAResultVOIDAndTransferToAZSupport()
    {
        var parameters = new List<SerializedDbParameter>
        {
            new("@STATO", SerializedDbParameter.SldDbType.Int16) { Value = (int)StatoRichiesta.Fatto },
            new("@MAIL", SerializedDbParameter.SldDbType.String) { Value = ISPCATAMail }
        };

        var strQuery = """
                       select dr.* from DATI_RICHIESTE dr 
                       inner join RICHIESTE r on dr.ID_RICHIESTA = r.ID_RICHIESTA
                       LEFT join DATI_SOGGETTI ds on ds.ID_DATI_RICHIESTE = dr.ID_DATI_RICHIESTE
                       where r.STATO = @STATO AND dr.STATO = @STATO and LEN(ALTRO1) > 0  and LEN(ALTRO2) > 0 AND ds.ID is null
                       and r.EMAIL = @MAIL
                       """;

        var dt = repository.Commands.GetDataTableAsync(strQuery, parameters);
        if (dt == null || dt.Exception != null || dt.Result?.Rows.Count < 1)
            return;

        foreach (DataRow row in dt.Result.Rows)
        {
            if (!int.TryParse(row["ALTRO1"].ToString(), out var idRichiesta) || idRichiesta < 1)
                continue;
            if (!int.TryParse(row["ALTRO2"].ToString(), out var idAffido) || idAffido < 1)
                continue;

            var toAdd = new ToAzSupportCatasti
            {
                IdRichiesta = idRichiesta,
                idAffido = idAffido,
                CodiceFiscale = row["CF_PIVA"].ToString(),
                RIGA = "Nessuna corrispondenza trovata",
                Nome = ""
            };

            Exception ex = null;
            var strADD = """
                         INSERT INTO risultati_catasto_new (id_richiesta, user_id, affido, codicefiscale, 
                                                            catasto_elenco, risultato_json, anagrafica_json,
                                                            created_at, updated_at, catasto_negativo, catasto_positivo) 
                         VALUES (@IdRichiesta, 1, @idAffido, @codiceFiscale, 'INNOLVA', @RIGA, '', NOW(), NOW(), '', '')
                         """;
            azSupportDB.Methods.ExecuteCommand(strADD,
                new List<SerializedDbParameter>
                {
                    new("@IdRichiesta", SerializedDbParameter.SldDbType.Int32) { Value = toAdd.IdRichiesta },
                    new("@RIGA", SerializedDbParameter.SldDbType.String) { Value = toAdd.RIGA },
                    new("@codiceFiscale", SerializedDbParameter.SldDbType.String) { Value = toAdd.CodiceFiscale },
                    new("@idAffido", SerializedDbParameter.SldDbType.Int32) { Value = toAdd.idAffido }
                }, ref ex);

            if (ex == null)
                // Devo togliere ALTRO2 ai dati richiesti per fare in modo che non vengano più presi in considerazione
                await repository.Commands.ExecuteCommandAsync(
                    $"UPDATE DATI_RICHIESTE SET ALTRO2 = NULL WHERE ID_DATI_RICHIESTE = {row["ID_DATI_RICHIESTE"]}");
        }
    }

    #endregion Private Methods
}