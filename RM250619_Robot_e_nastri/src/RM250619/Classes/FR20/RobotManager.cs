using fairino;
using System;
using System.Threading;
using System.Data;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using RMLib.Logger;
using RMLib.DataAccess;
using RMLib.PLC;
using RMLib.Alarms;
using RM.src.RM250619.Forms.Plant;
using RM.Properties;
using RMLib.MessageBox;
using RM.src.RM250619.Forms.DragMode;
using RM.src.RM250619.Classes.PLC;
using RM.src.RM250619.Classes.FR20.Jog;
using RM.src.RM250619.Classes.FR20;
using RM.src.RM250619.Classes.FR20.Properties;
using CookComputing.XmlRpc;
using static log4net.Appender.RollingFileAppender;
using System.Drawing.Drawing2D;
using Newtonsoft.Json.Linq;
using System.IO;

namespace RM.src.RM250619
{
    /// <summary>
    /// Gestisce il robot in tutte le sue funzioni, la classe contiene solo riferimenti statici poichè il robot è unico 
    /// nell'impianto. Nel caso se ne dovessero aggiungere dei nuovi bisognerà rifare la classe in modo che ci sia un array
    /// di Robot e i metodi per accedere alle funzioni di un singolo robot alla volta. 
    /// <br>Il robot restituisce come feedback per ogni metodo interno alla sua libreria un codice di errore che può essere
    /// controllato al fine di gestire la pagina degli allarmi.</br>
    /// <br>Il robot apparentemente si muove di pochi mm perciò non sta mai del tutto fermo, per fare il controllo sul movimento
    /// è necessario aggiungere degli offset.</br>
    /// <br>La libreria fairino presenta problemi a gestire la sincronizzazione tra comando ed esecuzione, per questo motivo 
    /// è difficile sapere a quale posizione il robot si sta muovendo. Inoltre sembra che a volte il robot non si fermi subito 
    /// al comando Stop, proprio per via della coda di istruzioni inviate.</br>
    /// </summary>
    public class RobotManager
    {
        #region Campi Statici e Proprietà

        #region Componenti Principali e Connessioni

        /// <summary>
        /// Logger
        /// </summary>
        private static readonly log4net.ILog log = LogHelper.GetLogger();
        /// <summary>
        /// Oggetto per l'accesso ai dati del robot nel database.
        /// </summary>
        private static readonly RobotDAOSqlite RobotDAO = new RobotDAOSqlite();
        /// <summary>
        /// Configurazione della connessione al database.
        /// </summary>
        private static readonly SqliteConnectionConfiguration DatabaseConnection = new SqliteConnectionConfiguration();
        /// <summary>
        /// Stringa di connessione al database.
        /// </summary>
        private static readonly string ConnectionString = DatabaseConnection.GetConnectionString();
        /// <summary>
        /// Oggetto di lock per garantire l'accesso thread-safe all'istanza del robot.
        /// </summary>
        private static readonly object _robotInstanceLock = new object();
        /// <summary>
        /// Campo privato contenente l'istanza del Robot dalla libreria fairino.
        /// </summary>
        private static Robot _robot;
        /// <summary>
        /// Proprietà pubblica e thread-safe per accedere all'istanza del Robot.
        /// </summary>
        public static Robot robot
        {
            get { lock (_robotInstanceLock) { return _robot; } }
            private set { lock (_robotInstanceLock) { _robot = value; } }
        }
        /// <summary>
        /// Gestisce i task in background.
        /// </summary>
        public readonly static TaskManager taskManager;
        /// <summary>
        /// IP statico assegnato al robot. Per modificarlo si deve usare il pannello dedicato.
        /// </summary>
        public static string RobotIpAddress = "192.168.2.70";

        #endregion

        #region Stato e Parametri del Robot

        /// <summary>
        /// Errore che restituisce il Robot.
        /// </summary>
        public static int err = 0;
        /// <summary>
        /// Codice principale errore Robot.
        /// </summary>
        public static int maincode = 0;
        /// <summary>
        /// Codice specifico errore Robot.
        /// </summary>
        public static int subcode = 0;
        /// <summary>
        /// Applicazione da far eseguire al Robot.
        /// </summary>
        public static string applicationName;
        /// <summary>
        /// Indica se la modalità del robot è al momento in automatica (true) o manuale (false).
        /// </summary>
        public static bool isAutomaticMode;
        /// <summary>
        /// Percentuale di velocità.
        /// </summary>
        public static int speed = 0;
        /// <summary>
        /// ID dello strumento in uso dal robot.
        /// </summary>
        public static int tool = 0;
        /// <summary>
        /// Utente che sta usando il robot.
        /// </summary>
        public static int user = 0;
        /// <summary>
        /// Carico massimo del robot in kg.
        /// </summary>
        public static int weight = 0;
        /// <summary>
        /// Percentuale di velocità.
        /// </summary>
        public static float vel = 0;
        /// <summary>
        /// Percentuale di accelerazione.
        /// </summary>
        public static float acc = 0;
        /// <summary>
        /// Fattore di scalatura di velocità.
        /// </summary>
        public static float ovl = 0;
        /// <summary>
        /// Valore che rappresenta la smoothness dei movimenti del robot (blend in ms). 
        /// </summary>
        public static float blendT = 0;
        /// <summary>
        /// Valore che rappresenta la smoothness dei movimenti del robot (blend in mm).
        /// </summary>
        public static float blendR = 0;
        /// <summary>
        /// Configurazione dello spazio giunto.
        /// </summary>
        public static int config = -1;
        /// <summary>
        /// Flag -> 0: blocking, 1: non_blocking.
        /// </summary>
        public static byte flag = 0;
        /// <summary>
        /// Estensione area di lavoro Robot.
        /// </summary>
        public static ExaxisPos ePos = new ExaxisPos(0, 0, 0, 0);
        /// <summary>
        /// Offset di posizione.
        /// </summary>
        public static DescPose offset = new DescPose();
        /// <summary>
        /// Frequenza registrazione punti in DragMode.
        /// </summary>
        public static int velRec = 500;
        /// <summary>
        /// Proprietà speed del Robot.
        /// </summary>
        public static int speedRobot = 30;
        /// <summary>
        /// Posizione TCP attuale del robot.
        /// </summary>
        public static DescPose TCPCurrentPosition = new DescPose(0, 0, 0, 0, 0, 0);
        /// <summary>
        /// Punto corrente precedente del Robot.
        /// </summary>
        public static DescPose previousTCPposition = new DescPose(0, 0, 0, 0, 0, 0);
        /// <summary>
        /// Raccoglie le proprietà del robot in un oggetto.
        /// </summary>
        public static RobotProperties robotProperties;
        /// <summary>
        /// Modalità operativa corrente.
        /// </summary>
        public static int mode = -1;
        /// <summary>
        /// Livello di collisione corrente.
        /// </summary>
        public static int currentCollisionLevel = 0;
        /// <summary>
        /// Tempo massimo in ms per controllare che il proxy stia comunicando
        /// </summary>
        private const int connectionCheckMaxTimeout = 500;

        #endregion

        #region Gestori di Componenti e Form

        /// <summary>
        /// Riferimento alla pagina degli allarmi.
        /// </summary>
        public static FormAlarmPage formAlarmPage;
        /// <summary>
        /// Istanza form di diagnostica.
        /// </summary>
        public static FormDiagnostics formDiagnostics;
        /// <summary>
        /// Gestore dei frame del robot.
        /// </summary>
        private static Frames frameManager;
        /// <summary>
        /// Gestore dei tool del robot.
        /// </summary>
        private static Tools toolManager;
        /// <summary>
        /// Gestore delle collisioni del robot.
        /// </summary>
        private static Collisions collisionManager;

        #endregion

        #region Variabili di Stato per la Logica di Controllo

        // --- Stato connessione e allarmi ---
        /// <summary>
        /// Flag che indica un errore di connessione con il robot.
        /// </summary>
        private static readonly bool Connection_Robot_Error = false;
        /// <summary>
        /// Dizionario di allarmi per evitare segnalazioni duplicate.
        /// </summary>
        private static readonly Dictionary<string, bool> allarmiSegnalati = new Dictionary<string, bool>();
        /// <summary>
        /// Rappresenta lo stato precedente della connessione al PLC.
        /// </summary>
        private static bool prevIsPlcConnected = true;

        // --- Stato movimento e posizione ---
        /// <summary>
        /// A true quando il punto corrente del Robot si trova nel punto endingPoint passato come parametro.
        /// </summary>
        public static bool inPosition = false;
        /// <summary>
        /// Parametro da usare per eseguire inPosition.
        /// </summary>
        public static DescPose endingPoint = new DescPose(0, 0, 0, 0, 0, 0);
        /// <summary>
        /// Parametro da usare per eseguire in position sulla pose del tracker calcolata.
        /// </summary>
        public static DescPose trackerEndingPoint = new DescPose(0, 0, 0, 0, 0, 0);
        /// <summary>
        /// A true quando il robot si trova in safe zone.
        /// </summary>
        public static bool isInSafeZone = false;
        /// <summary>
        /// A true quando il robot si trova in home zone.
        /// </summary>
        public static bool isInHomePosition = false;
        /// <summary>
        /// Stato precedente di isInSafeZone per rilevare i cambiamenti.
        /// </summary>
        private static bool? prevIsInSafeZone = null;
        /// <summary>
        /// Variabile per memorizzare lo stato precedente di isInHomePosition.
        /// </summary>
        private static bool? previousIsInHomePosition = null;
        /// <summary>
        /// Timestamp di quando il robot ha iniziato a muoversi, per logica di debounce.
        /// </summary>
        static DateTime? robotMovingStartTime = null;

        // --- Stato ciclo applicazione ---
        /// <summary>
        /// A true quando viene terminata la routine del ciclo.
        /// </summary>
        public static bool stopCycleRoutine = false;
        /// <summary>
        /// A true quando si richiede lo stop del ciclo del Robot.
        /// </summary>
        public static bool stopCycleRequested = false;
        /// <summary>
        /// A true quando viene richiesta una pausa del ciclo.
        /// </summary>
        public static bool pauseCycleRequested = false;
        /// <summary>
        /// A true quando il ciclo deve riprendere da un punto precedente.
        /// </summary>
        public static bool riprendiCiclo = false;
        /// <summary>
        /// Indica l'indice del punto corrente nel ciclo.
        /// </summary>
        public static int currentIndex = -1;

        // --- Stato catena ---
        /// <summary>
        /// Contatore spostamento catena.
        /// </summary>
        public static int chainPos = 0;
        /// <summary>
        /// A true quando bisogna fermare l'updater del contatore catena.
        /// </summary>
        public static bool stopChainUpdaterThread = false;

        // --- Stato Abilitazione e Modalità ---
        /// <summary>
        /// Stato attuale isEnabled del robot.
        /// </summary>
        public static bool isEnabledNow = false;
        /// <summary>
        /// Stato precedente isEnable.
        /// </summary>
        private static bool prevIsEnable = false;
        /// <summary>
        /// Stato precedente isNotEnable.
        /// </summary>
        private static bool prevIsNotEnable = false;
        /// <summary>
        /// Stato precedente di robotReadyToStart.
        /// </summary>
        private static bool prevRobotReadyToStart = false;
        /// <summary>
        /// Stato precedente di robotHasProgramInMemory.
        /// </summary>
        private static bool prevRobotHasProgramInMemory = false;
        /// <summary>
        /// Rappresenta il valore della modalità automatica nello step precedente.
        /// </summary>
        private static bool prevIsAuto = false;
        /// <summary>
        /// Rappresenta il valore della modalità manuale nello step precedente.
        /// </summary>
        private static bool prevIsManual = false;
        /// <summary>
        /// Rappresenta il valore della modalità Off nello step precedente.
        /// </summary>
        private static bool prevIsOff = false;
        /// <summary>
        /// Modalità precedente letta dal PLC.
        /// </summary>
        private static int lastMode = -1;
        /// <summary>
        /// Timestamp dell'ultima modifica di modalità.
        /// </summary>
        private static DateTime lastModeChangeTime;
        /// <summary>
        /// Modalità stabile da impostare dopo il debounce.
        /// </summary>
        private static int stableMode = -1;
        /// <summary>
        /// Ultimo errore del robot
        /// </summary>
        public static int robotError = 0;
        /// <summary>
        /// Stato del robot
        /// </summary>
        public static int robotStatus = 0;
        /// <summary>
        /// Modalità corrente letta dal robot 0:auto, 1:manual
        /// </summary>
        public static int currentRobotMode = -1;
        /// <summary>
        /// Indica se il robot è al momento enabled: 1, disabled: 0
        /// </summary>
        public static int currentRobotEnableStatus = -1;
        /// <summary>
        /// Tool usato al momento
        /// </summary>
        public static int currentTool = 0;
        /// <summary>
        /// Frame impostato al momento
        /// </summary>
        public static int currentUser = 0;
        /// <summary>
        /// Stato enable del robot
        /// </summary>
        public static int robotEnableStatus = 0;
        /// <summary>
        /// Speed utilizzata in home routine
        /// </summary>
        private static readonly int homeRoutineSpeed = 5;
        /// <summary>
        /// Velocity utilizzata in home routine
        /// </summary>
        private static readonly int homeRoutineVel = 100;
        /// <summary>
        /// Acceleration utilizzata in home routine
        /// </summary>
        private static readonly int homeRoutineAcc = 100;

        // --- Drag & Teach e Varie ---
        /// <summary>
        /// Lista di punti da visualizzare.
        /// </summary>
        public static List<PointPosition> positionsToSend = new List<PointPosition>();
        /// <summary>
        /// Punto da aggiungere alla lista di posizioni.
        /// </summary>
        public static PointPosition positionToSend = new PointPosition();
        /// <summary>
        /// Lista di punti da salvare.
        /// </summary>
        public static List<PointPosition> positionsToSave = new List<PointPosition>();
        /// <summary>
        /// Flag per avviare/fermare il recupero della posizione del tracker.
        /// </summary>
        public static bool getTrackerPosition = false;
        /// <summary>
        /// A true quando non si vuole eseguire retrieve delle coordinate dal tracker.
        /// </summary>
        public static bool stopFetchTrackerData = false;
        /// <summary>
        /// Callback per il timer di teaching.
        /// </summary>
        private static readonly TimerCallback timerCallback;
        /// <summary>
        /// Timer usato per il teaching lineare.
        /// </summary>
        private static readonly Timer timer;

        // --- Position Checker ---
        /// <summary>
        /// Oggetto usato per eseguire inPosition dei punti.
        /// </summary>
        private static PositionChecker checker_pos;
        /// <summary>
        /// Oggetto usato per controllare che un punto sia nella safeZone.
        /// </summary>
        private static PositionChecker checker_safeZone;
        /// <summary>
        /// Checker per zona ingombro home
        /// </summary>
        private static PositionChecker checker_ingombro_home;
        /// <summary>
        /// Checker per zona di pick
        /// </summary>
        private static PositionChecker checker_ingombro_pick;
        /// <summary>
        /// Checker per zona di place del pallet 1
        /// </summary>
        private static PositionChecker checker_ingombro_place_pallet_1;
        /// <summary>
        /// Checker per zona di place del pallet 2
        /// </summary>
        private static PositionChecker checker_ingombro_place_pallet_2;

        #endregion

        #region Tempi di Delay dei Task

        /// <summary>
        /// Periodo di refresh per il task ad alta priorità.
        /// </summary>
        private readonly static int highPriorityRefreshPeriod = 20;
        /// <summary>
        /// Periodo di refresh per il task degli ausiliari.
        /// </summary>
        private readonly static int auxiliaryThreadRefreshPeriod = 200;
        /// <summary>
        /// Periodo di refresh per il task a bassa priorità.
        /// </summary>
        private readonly static int lowPriorityRefreshPeriod = 200;
        /// <summary>
        /// Periodo di refresh per il task che comunica al plc
        /// </summary>
        private readonly static int plcComTaskRefreshPeriod = 600;
        /// <summary>
        /// Periodo di refresh per il task che verifica la connessione al robot
        /// </summary>
        private readonly static int robotComTaskRefreshPeriod = 500;
        /// <summary>
        /// Periodo di refresh all'interno del metodo ApplicationTaskManager
        /// </summary>
        private readonly static int applicationTaskManagerRefreshPeriod = 100;
        /// <summary>
        /// Periodo di refresh all'interno del metodo SafetyYaskManager
        /// </summary>
        private readonly static int safetyTaskManagerRefreshPeriod = 100;

        #endregion

        #region Parametri ciclo

        /// <summary>
        /// Riga della matrice di carico del pallet
        /// </summary>
        public static int riga = 0;
        /// <summary>
        /// Colonna della matrice di carico del pallet
        /// </summary>
        public static int colonna = 0;
        /// <summary>
        /// Strato della matrice di carico del pallet
        /// </summary>
        public static int strato = 0;

        /// <summary>
        /// Parametro larghezza della focaccia da HMI
        /// </summary>
        public static int larghezzaScatola = 300;
        /// <summary>
        /// Parametro profondità della focaccia da HMI
        /// </summary>
        public static int lunghezzaScatola = 300;
        /// <summary>
        /// Altezza del pallet da HMI
        /// </summary>
        public static int altezzaScatola = 100;

        /// <summary>
        /// Larghezza del pallet da HMI
        /// </summary>
        public static int larghezzaPallet = 800;
        /// <summary>
        ///  Lunghezza del pallet da HMI
        /// </summary>
        public static int lunghezzaPallet = 1200;
        /// <summary>
        /// Altezza del pallet da HMI
        /// </summary>
        public static int altezzaPallet = 100;

        #endregion

        #region Stati precedenti dei comandi

        /// <summary>
        /// Memorizza lo stato precedente della variabile open/close grippers dal PLC
        /// </summary>
        private static bool previousGripperStatus = false;
        /// <summary>
        /// Memorizza lo stato precedente della variabile on/off barrier status dal PLC
        /// </summary>
        private static bool previousBarrierStatus = false;
        /// <summary>
        /// Memorizza lo stato precedente della variabile start ciclo dal PLC
        /// </summary>
        private static bool previousStartCommandStatus = false;
        /// <summary>
        /// Memorizza lo stato precedente della variabile stop ciclo dal PLC
        /// </summary>
        private static int previousStopCommandStatus = 0;
        /// <summary>
        /// Memorizza lo stato precedente della variabile go to home position dal PLC
        /// </summary>
        private static bool previousHomeCommandStatus = false;
        /// <summary>
        /// Memorizza lo stato della variabile selected pallet dal PLC
        /// </summary>
        private static int previousPalletCommandNumber = 0;
        /// <summary>
        /// Memorizza lo stato della variabile selected pallet dal PLC
        /// </summary>
        private static int previousFormatCommandNumber = 0;
        /// <summary>
        /// Memorizza lo stato della variabile selected box format dal PLC
        /// </summary>
        private static int previousBoxFormatCommandNumber = 0;
        /// <summary>
        /// Memorizza lo stato precedente del formato selezionato
        /// </summary>
        private static int previousSelectedFormat = 0;
        /// <summary>
        /// Memorizza lo stato precedente della variabile on/off jog nastro dal PLC
        /// </summary>
        private static bool previousJogNastroCommandStatus = false;

        #endregion

        #region Variabili Versioni Robot

        /// <summary>
        /// Versione SDK del controllore.
        /// </summary>
        public static string RobotSdkVer = "##########";
        /// <summary>
        /// Modello del robot.
        /// </summary>
        public static string RobotModelVer = "##########";
        /// <summary>
        /// Versione web.
        /// </summary>
        public static string RobotWebVer = "##########";
        /// <summary>
        /// Versione controller.
        /// </summary>
        public static string RobotControllerVer = "##########";
        /// <summary>
        /// Versione del firmware della control box.
        /// </summary>
        public static string RobotFwBoxBoardVer = "##########";
        /// <summary>
        /// Versione firmware driver 1.
        /// </summary>
        public static string RobotFwDriver1Ver = "##########";
        /// <summary>
        /// Versione firmware driver 2.
        /// </summary>
        public static string RobotFwDriver2Ver = "##########";
        /// <summary>
        /// Versione firmware driver 3.
        /// </summary>
        public static string RobotFwDriver3Ver = "##########";
        /// <summary>
        /// Versione firmware driver 4.
        /// </summary>
        public static string RobotFwDriver4Ver = "##########";
        /// <summary>
        /// Versione firmware driver 5.
        /// </summary>
        public static string RobotFwDriver5Ver = "##########";
        /// <summary>
        /// Versione firmware driver 6.
        /// </summary>
        public static string RobotFwDriver6Ver = "##########";
        /// <summary>
        /// Versione firmware della scheda end-effector.
        /// </summary>
        public static string RobotFwEndBoardVer = "##########";
        /// <summary>
        /// Versione hardware della control box.
        /// </summary>
        public static string RobotHwBoxBoardVer = "##########";
        /// <summary>
        /// Versione hardware driver 1.
        /// </summary>
        public static string RobotHwDriver1Ver = "##########";
        /// <summary>
        /// Versione hardware driver 2.
        /// </summary>
        public static string RobotHwDriver2Ver = "##########";
        /// <summary>
        /// Versione hardware driver 3.
        /// </summary>
        public static string RobotHwDriver3Ver = "##########";
        /// <summary>
        /// Versione hardware driver 4.
        /// </summary>
        public static string RobotHwDriver4Ver = "##########";
        /// <summary>
        /// Versione hardware driver 5.
        /// </summary>
        public static string RobotHwDriver5Ver = "##########";
        /// <summary>
        /// Versione hardware driver 6.
        /// </summary>
        public static string RobotHwDriver6Ver = "##########";
        /// <summary>
        /// Versione hardware della scheda end-effector.
        /// </summary>
        public static string RobotHwEndBoardVer = "##########";
        /// <summary>
        /// IP corrente del controllore.
        /// </summary>
        public static string RobotCurrentIP = "##########";

        #endregion

        #region Eventi Pubblici

        /// <summary>
        /// Evento invocato quando viene generato un allarme.
        /// </summary>
        public static event EventHandler AllarmeGenerato;
        /// <summary>
        /// Evento invocato quando gli allarmi vengono resettati.
        /// </summary>
        public static event EventHandler AllarmeResettato;
        /// <summary>
        /// Evento invocato al termine della routine per riabilitare i tasti per riavvio della routine.
        /// </summary>
        public static event EventHandler CycleRoutineStarted;
        /// <summary>
        /// Evento invocato dalla rpoutine go to home position
        /// </summary>
        public static event EventHandler HomeRoutineStarted;
        /// <summary>
        /// Evento invocato per riabilitare i tasti della modalità Drag.
        /// </summary>
        public static event EventHandler EnableDragModeButtons;
        /// <summary>
        /// Viene invocato quando si modifica la velocità del Robot.
        /// </summary>
        public static event EventHandler RobotVelocityChanged;
        /// <summary>
        /// Viene invocato quando si modifica la modalità del Robot.
        /// </summary>
        public static event EventHandler RobotModeChanged;
        /// <summary>
        /// Viene invocato quando si rileva che il robot si sta muovendo.
        /// </summary>
        public static event EventHandler RobotIsMoving;
        /// <summary>
        /// Evento scatenato quando il robot cambia posizione (per la colorazione della UI).
        /// </summary>
        public static event EventHandler RobotPositionChanged;
        /// <summary>
        /// Evento scatenato quando riparte il ciclo.
        /// </summary>
        public static event EventHandler CycleRestarted;
        /// <summary>
        /// Evento scatenato quando viene aggiunto un punto in modalità Drag.
        /// </summary>
        public static event EventHandler PointPositionAdded;
        /// <summary>
        /// Evento scatenato quando viene richiesto lo start della teach mode
        /// </summary>
        public static event EventHandler RequestedStartTeach;
        /// <summary>
        /// Evento scatenato quando viene richiesto lo stop della teach mode
        /// </summary>
        public static event EventHandler RequestedStopTeach;
        /// <summary>
        /// Evento scatenato quando il robot arriva in home
        /// </summary>
        public static event EventHandler RobotInHomePosition;
        /// <summary>
        /// Evento scatenato quando il robot esce dalla home position
        /// </summary>
        public static event EventHandler RobotNotInHomePosition;
        /// <summary>
        /// Evento scatenato quando le pinze si chiudono
        /// </summary>
        public static event EventHandler GripperStatusON;
        /// <summary>
        /// Evento scatenato quando le pinze si aprono
        /// </summary>
        public static event EventHandler GripperStatusOFF;
        /// <summary>
        /// Evento invocato per disattivare/attivare il pulsante di go to home position in honme page
        /// </summary>
        public static event EventHandler EnableButtonHome;
        /// <summary>
        /// Evento invocato per disattivare/attivare i pulsanti di start e stop ciclo in home page
        /// </summary>
        public static event EventHandler EnableCycleButtons;
        /// <summary>
        /// Evento invocato al termine della routine per riabilitare i tasti per riavvio della routine
        /// </summary>
        public static event EventHandler EnableButtonCycleEvent;
        /// <summary>
        /// Evento invocato quanto dall'hmi viene rischiesto di registrare uno specifico punto
        /// </summary>
        public static event EventHandler<RobotPointRecordingEventArgs> RecordPoint;

        #endregion

        #region Metodi wrapper robot

        /// <summary>
        /// Metodo che mette in pausa il Robot
        /// </summary>
        public static int PauseMotion()
        {
            int err = robot.PauseMotion();
            if (err != 0)
            {
                log.Error("pause err: " + err);
            }
            else
            {
                log.Info("pause err: " + err);
            }
            return err;
        }

        /// <summary>
        /// Metodo che riprende movimento Robot
        /// </summary>
        public static int ResumeMotion()
        {
            int err = robot.ResumeMotion();
            if (err != 0)
            {
                log.Error("resume err: " + err);
            }
            else
            {
                log.Info("resume err: " + err);
            }
            return err;
        }

        /// <summary>
        /// Metodo che mette in stop il Robot
        /// </summary>
        public static int StopMotion()
        {
            int err = robot.StopMotion();
            if (err != 0)
            {
                log.Error("stop err: " + err);
            }
            else
            {
                log.Info("stop err: " + err);
            }
            return err;
        }

        /// <summary>
        /// Abilita o disabilita il Robot
        /// </summary>
        /// <param name="enableFlag"></param>
        private static int EnableRobot(byte enableFlag)
        {
            int err = robot.RobotEnable(enableFlag);
            if (err != 0)
            {
                if (enableFlag == 1)
                    log.Error("enable robot err: " + err);
                else
                    log.Error("disable robot err: " + err);
            }
            else
            {
                if (enableFlag == 1)
                    log.Info("enable robot err: " + err);
                else
                    log.Info("disable robot err: " + err);
            }
            return err;
        }

        /// <summary>
        /// Imposta la modalità operativa del robot: 
        /// <para>0 = automatico</para>
        /// <para>1 = manuale</para>
        /// </summary>
        /// <param name="mode"></param>
        public static int SetRobotMode(int mode)
        {
            if (mode != 0 && mode != 1)
                return -1;

            int err = robot.Mode(mode);
            isAutomaticMode = mode == 0;

            if (err != 0)
            {
                log.Error("Errore durante cambio modalità robot a " + mode + " : Codice errore " + err);
            }
            else
            {
                log.Info("Cambio modalità robot a " + mode + " completato");
            }
            return err;
        }

        /// <summary>
        /// Imposta la velocità di movimento del robot in percentuale
        /// </summary>
        /// <param name="speedPerc"></param>
        /// <returns></returns>
        public static bool SetRobotSpeed(int speedPerc)
        {
            int errSpeed = robot.SetSpeed(speedPerc);
            if (errSpeed != 0)
            {
                log.Error("Errore durante update robot speed : " + errSpeed);
                GenerateAlarm(0, 4);
                return false;
            }
            log.Info("[Speed] velocita robot impostata a : " + speedPerc);
            return true;
        }

        /// <summary>
        /// Imposta il payload
        /// </summary>
        /// <param name="payload"></param>
        /// <returns></returns>
        public static bool SetRobotPayload(int payload)
        {
            int errPayload = robot.SetLoadWeight(0, payload);
            if (errPayload != 0)
            {
                log.Error("Errore durante update robot payload : " + errPayload);
                GenerateAlarm(0, 4);
                return false;
            }
            log.Info("[Payload] Peso robot impostato a : " + payload);
            return true;
        }

        /// <summary>
        /// Imposta le proprietà principali del robot: speed-frame-tool-collision levels
        /// </summary>
        /// <returns></returns>
        private static bool SetRobotProperties()
        {
            if (!SetRobotSpeed(robotProperties.Speed))
                return false;

            if (!toolManager.ChangeRobotTool(tool))
                return false;

            if (!frameManager.ChangeRobotFrame(user))
                return false;

            if (!collisionManager.ChangeRobotCollision(currentCollisionLevel))
                return false;

            if (!SetRobotPayload(robotProperties.Weight))
                return false;

            return true;
        }

        /// <summary>
        /// Metodo per reset errori Robot
        /// </summary>
        public static int ClearRobotAlarm()
        {
            int err = robot.ResetAllError();
            if (err != 0)
            {
                log.Error("reset robot alarms err: " + err);
            }
            else
            {
                log.Info("reset robot alarms err: " + err);
            }
            return err;
        }

        /// <summary>
        /// Invia comando al robot per calcolare la cinematica inversa e ottenere la posizione dei giunti a partire dalle coordinate
        /// </summary>
        /// <param name="pose"></param>
        /// <param name="jPos"></param>
        /// <param name="type"></param>
        /// <param name="config"></param>
        public static int GetInverseKin(DescPose pose, ref JointPos jPos, int type = 0, int config = -1)
        {
            int err = robot.GetInverseKin(type, pose, config, ref jPos);

            if (err != 0)
            {
                log.Error("Errore durante calcolo cinematica inversa : " + err);
            }

            return err;
        }

        /// <summary>
        /// Invia comando al robot per calcolare la cinematica inversa 
        /// </summary>
        /// <param name="jPos"></param>
        /// <param name="pose"></param>
        public static int GetForwardKin(JointPos jPos, ref DescPose pose)
        {
            int err = robot.GetForwardKin(jPos, ref pose);

            if (err != 0)
            {
                log.Error("Errore durante calcolo cinematica diretta : " + err);
            }

            return err;
        }

        /// <summary>
        /// Ottiene lo stato corrente del robot sotto forma di struct
        /// </summary>
        /// <param name="robot_state_pkg"></param>
        /// <returns></returns>
        public static int GetRobotRealTimeState(ref ROBOT_STATE_PKG robot_state_pkg)
        {
            int err = robot.GetRobotRealTimeState(ref robot_state_pkg);

            if (err != 0)
            {
                log.Error("Errore durante get status robot : " + err);
            }

            return err;
        }

        public static int MoveL(JointPos jPos, DescPose pose, int tool, int user, float vel, float acc, float ovl,
            float blendR, ExaxisPos epos, byte search, byte offsetFlag, DescPose offsetPos, int overSpeedStrategy = 0, int speedPercent = 10)
        {
            int err = robot.MoveL(jPos, pose, tool, user, vel, acc, ovl, blendR, epos, search, offsetFlag, offsetPos, overSpeedStrategy, speedPercent);
            if (err != 0)
            {
                GetRobotMovementCode(err);
            }
            return err;
        }

        public static int MoveL(JointPos jPos, DescPose pose, int tool, int user, float vel, float acc, float ovl,
            float blendR, int blendMode, ExaxisPos epos, byte search, byte offsetFlag, DescPose offsetPos, int overSpeedStrategy = 0, int speedPercent = 10)
        {
            int err = robot.MoveL(jPos, pose, tool, user, vel, acc, ovl, blendR, blendMode, epos, search, offsetFlag, offsetPos, overSpeedStrategy, speedPercent);
            if (err != 0)
            {
                GetRobotMovementCode(err);
            }
            return err;
        }

        public static int MoveJ(JointPos jPos, DescPose pose, int tool, int user, float vel, float acc, float ovl,
           ExaxisPos epos, float blendT, byte offsetFlag, DescPose offsetPos)
        {
            int err = robot.MoveJ(jPos, pose, tool, user, vel, acc, ovl, epos, blendT, offsetFlag, offsetPos);
            if (err != 0)
            {
                GetRobotMovementCode(err);
            }
            return err;
        }

        public static int StartJOG(byte refType, byte nb, byte dir, float vel, float acc, float maxDis)
        {
            int err = robot.StartJOG(refType, nb, dir, vel, acc, maxDis);
            if (err != 0)
            {

            }
            return err;
        }

        public static int StopJOG(byte stopByte)
        {
            int err = robot.StopJOG(stopByte);
            if (err != 0)
            {

            }
            return err;
        }

        public static int ImmStopJOG()
        {
            int err = robot.ImmStopJOG();
            if (err != 0)
            {

            }
            return err;
        }

        #endregion

        #region Step cicli

        /// <summary>
        /// True quando può partire la PlaceRoutine
        /// </summary>
        public static bool startPlaceRoutine = false;
        /// <summary>
        /// True quando può partire la HomeRoutine
        /// </summary>
        public static bool startHomeRoutine = false;
        /// <summary>
        /// True quando il ciclo puo essere avviato
        /// </summary>
        public static bool startCycle = false;
        /// <summary>
        /// Specifica se il robot è abilitato
        /// </summary>
        public static bool robotEnable = true;
        /// <summary>
        /// A true se robot in movimento
        /// </summary>
        private static bool isRobotMoving = false;
        /// <summary>
        /// A true quando robot pronto
        /// </summary>
        private static bool robotStarted = false;
        /// <summary>
        /// A true quando robot pronto
        /// </summary>
        private static bool robotOn = false;
        /// <summary>
        /// A true quando robot pronto
        /// </summary>
        private static bool robotReady = false;
        /// <summary>
        /// Indica la prenotazione di stop ciclo, prima di terminare il thread aspetta che sia stato fatto il place
        /// </summary>
        private static bool requestStopCycle = false;
        /// <summary>
        /// True quando le pinze del roboto sono state chiuse
        /// </summary>
        public static bool gripperClosed = false;
        /// <summary>
        /// True quando devo aprire le pinze
        /// </summary>
        public static bool closeGripper = false;
        /// <summary>
        /// Indica se il robot in è in pick position
        /// </summary>
        public static bool inPickPosition = false;
        /// <summary>
        /// True quando le pinze del robot sono aperte
        /// </summary>
        public static bool gripperOpened = false;
        /// <summary>
        /// True quando le devo aprire le pinze
        /// </summary>
        public static bool openGripper = false;
        /// <summary>
        /// Stato precedente ingombro nastro
        /// </summary>
        private static bool prevRobotOutPick = true;
        /// <summary>
        /// Stato precedente ingombro teglia 1
        /// </summary>
        private static bool prevRobotOutPlace = true;
        /// <summary>
        /// Stato precedente ingombro teglia 2
        /// </summary>
        private static bool prevRobotOutWelding = true;
        /// <summary>
        /// Stato precedente ingombro home position
        /// </summary>
        private static bool? prevInHomePos = null;
        /// <summary>
        /// Memorizza lo stato precedente della variabile on/off barrier status dal PLC
        /// </summary>
        private static int previousBarrierPauseStatus = 0;
        /// <summary>
        /// Memorizza lo stato precedente della variabile on/off barrier status dal PLC
        /// </summary>
        private static int previousBarrierResumeStatus = 0;
        /// <summary>
        /// Memorizza lo stato precedente della richiesta di registrazione punto
        /// </summary>
        private static int previousRecordPointRequest = -1;
        /// <summary>
        /// Memorizza lo stato precedente della richiesta di reset degli allarmi
        /// </summary>
        private static int previousAlarmResetRequested = -1;
        /// <summary>
        /// Stato precedente fuori ingombro
        /// </summary>
        private static bool prevFuoriIngombro = false;
        /// <summary>
        /// Offset sull'asse x per spostamento su teglie
        /// </summary>
        public static double xOffset = -150;
        /// <summary>
        /// Offset sull'asse y per spostamento su teglie
        /// </summary>
        public static double yOffset = 200;
        /// <summary>
        /// Numero di tentativi di ping al robot
        /// </summary>
        public static int numAttempsRobotPing = 0;
        /// <summary>
        /// Velocità di override del Robot
        /// </summary>
        public static int velocityOverride = 0;
        /// <summary>
        /// Indica se il robot è in pausa
        /// </summary>
        public static bool robotInPause = false;
        /// <summary>
        /// Riferimento allo step delle normal variables corrente
        /// </summary>
        public static int step = 0;
        /// <summary>
        /// A true quando viene richiesto lo stop del ciclo routine del robot
        /// </summary>
        public static bool robotCycleStopRequested = false;
        /// <summary>
        /// A true quando si trova in posizione di Pick
        /// </summary>
        public static bool isInPositionPick = false;
        /// <summary>
        /// A true quando si trova in posizione di Place 1
        /// </summary>
        public static bool isInPositionPlace1 = false;
        /// <summary>
        /// A true quando si trova in posizione di Place 2
        /// </summary>
        public static bool isInPositionPlace2 = false;
        /// <summary>
        /// A true quando il robot si trova in home zone
        /// </summary>
        public static bool isInHomeZone = false;
        /// <summary>
        /// A true quando si trova in posizione di home
        /// </summary>
        public static bool isInPositionHome = false;
        /// <summary>
        /// A true quando il robot viene messo in pausa
        /// </summary>
        public static bool robotIsPaused = false;
        /// <summary>
        /// Salva stato di override velocità precedente
        /// </summary>
        private static int previousVel = 0;
        /// <summary>
        /// Richiesta stop ciclo home
        /// </summary>
        static bool stopHomeRoutine = false;
        /// <summary>
        /// Step ciclo home
        /// </summary>
        static int stepHomeRoutine = 0;
        /// <summary>
        /// A true quando robot in modalità automatica
        /// </summary>
        private static bool isAuto = false;
        /// <summary>
        /// A true quando robot in modalità manuale
        /// </summary>
        private static bool isManual = false;
        /// <summary>
        /// Valore di avvio ciclo main
        /// </summary>
        public static int CycleRun_Main = 0;
        /// <summary>
        /// Valore di avvio ciclo pick
        /// </summary>
        public static int CycleRun_Pick = 0;
        /// <summary>
        /// Valore di avvio ciclo place
        /// </summary>
        public static int CycleRun_Place = 0;
        /// <summary>
        /// Valore di avvio ciclo home
        /// </summary>
        public static int CycleRun_Home = 0;
        /// <summary>
        /// Segnale di stop della pick routine
        /// </summary>
        static bool stopPickRoutine = false;
        /// <summary>
        /// Step ciclo di pick
        /// </summary>
        static int stepPick = 0;
        /// <summary>
        /// Segnale di stop della place routine
        /// </summary>
        static bool stopPlaceRoutine = false;
        /// <summary>
        /// Step ciclo di place
        /// </summary>
        static int stepPlace = 0;
        /// <summary>
        /// Valore enable robot
        /// </summary>
        private static bool isEnable = false;
        /// <summary>
        /// Valore not enable robot
        /// </summary>
        private static bool isNotEnable = false;

        #endregion

        #region Nomi tasks

        /// <summary>
        /// Nome del task high priority
        /// </summary>
        public static string TaskHighPriorityName = nameof(CheckHighPriority);
        /// <summary>
        /// Nome del task low priority
        /// </summary>
        public static string TaskLowPriorityName = nameof(CheckLowPriority);
        /// <summary>
        /// Nome del task auxiliary worker
        /// </summary>
        public static string TaskAuxiliaryWorkerName = nameof(AuxiliaryWorker);
        /// <summary>
        /// Nome del task plc com handler
        /// </summary>
        public static string TaskPlcComHandlerName = nameof(PlcComHandler);
        /// <summary>
        /// Nome del task check robot com
        /// </summary>
        public static string TaskCheckRobotConneciton = nameof(CheckRobotConnection);
        /// <summary>
        /// Nome del task application manager
        /// </summary>
        public static string TaskApplicationManager = nameof(ApplicationTaskManager);
        /// <summary>
        /// Nome del task safety manager
        /// </summary>
        public static string TaskSafetyManager = nameof(SafetyTaskManager);
        /// <summary>
        /// Nome del task main cycle
        /// </summary>
        public static string TaskMainCycle = nameof(MainCycle);
        /// <summary>
        /// Nome del task home routine
        /// </summary>
        public static string TaskHomeRoutine = nameof(HomeRoutine);

        #endregion

        #region Token per task interni

        ///// <summary>
        ///// Token per fermare il ciclo di pick
        ///// </summary>
        //private static CancellationTokenSource pickBox_cts;

        ///// <summary>
        ///// Token per fermare il ciclo di place
        ///// </summary>
        //private static CancellationTokenSource placeBox_cts;

        #endregion

        #endregion

        #region Metodi della classe RobotManager

        /// <summary>
        /// Costruttore statico, chiamato dal programma in automatico all'inizio
        /// </summary>
        static RobotManager()
        {
            taskManager = new TaskManager();
            taskManager.StartTaskChecker();
        }

        /// <summary>
        /// Metodo che inizializza Robot e lo accende
        /// </summary>
        /// <param name="robotIpAddress">Indirizzo IP Robot</param>
        /// <returns></returns>
        public static bool InitRobot(string robotIpAddress)
        {
            formAlarmPage = new FormAlarmPage();
            formAlarmPage.AlarmsCleared += RMLib_AlarmsCleared;

            formDiagnostics = new FormDiagnostics();

            // Istanzio il robot
            RobotIpAddress = robotIpAddress;
            robot = new Robot();
            string logDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
            robot.LoggerInit(FrLogType.ASYNC, FrLogLevel.ERROR, logDirectory, 2, 2);
            robot.RPC(RobotIpAddress);
            AlarmManager.isRobotConnected = true;

            RefresherTask.AddUpdate(PLCTagName.Automatic_Start, 0, "INT16");
            // vel = Convert.ToInt16(PLCConfig.appVariables.getValue("PLC1_" + "speedRobot"));

            RefresherTask.AddUpdate(PLCTagName.VersionYear, 2025, "INT16");
            RefresherTask.AddUpdate(PLCTagName.VersionMonth, 8, "INT16");
            RefresherTask.AddUpdate(PLCTagName.VersionDay, 28, "INT16");

            // Faccio partire i manager
            frameManager = new Frames(robot);
            toolManager = new Tools(robot);
            collisionManager = new Collisions(robot);

            // Inizializzazione mode
            ROBOT_STATE_PKG robot_state_pkg = new ROBOT_STATE_PKG();
            //robot.GetRobotRealTimeState(ref robot_state_pkg);
            GetRobotRealTimeState(ref robot_state_pkg);
            currentRobotMode = robot_state_pkg.robot_mode;
            isAutomaticMode = currentRobotMode == 0;

            // Faccio partire i task
            taskManager.AddTask(TaskCheckRobotConneciton, CheckRobotConnection, TaskType.LongRunning, true);
            taskManager.AddTask(TaskHighPriorityName, CheckHighPriority, TaskType.LongRunning, true);
            taskManager.AddTask(TaskAuxiliaryWorkerName, AuxiliaryWorker, TaskType.LongRunning, true);
            taskManager.AddTask(TaskLowPriorityName, CheckLowPriority, TaskType.LongRunning, true);
            taskManager.AddTask(TaskApplicationManager, ApplicationTaskManager, TaskType.LongRunning, true);
            taskManager.AddTask(TaskPlcComHandlerName, PlcComHandler, TaskType.LongRunning, true);
            taskManager.AddTask(TaskSafetyManager, SafetyTaskManager, TaskType.LongRunning, true);

            taskManager.StartTask(TaskCheckRobotConneciton);
            taskManager.StartTask(TaskSafetyManager);
            taskManager.StartTask(TaskHighPriorityName);
            taskManager.StartTask(TaskAuxiliaryWorkerName);
            taskManager.StartTask(TaskLowPriorityName);
            taskManager.StartTask(TaskApplicationManager);
            taskManager.StartTask(TaskPlcComHandlerName);

            log.Info("Task di background del robot avviati tramite TaskManager.");

            if (err == -4)
            {
                log.Error("RPC exception durante Init del Robot");
                return false;
            }

            // Se fallisce setting della proprietà del Robot
            if (!GetRobotProperties())
                return false;

            if (!SetRobotProperties())
            {
                log.Error("Errore durante set parametri del robot");
            }

            log.Info("Parametri del robot assegnati");

            GetRobotInfo();

            ResetPLCVariables();

            return true;
        }

        #region Task di servizio

        /// <summary>
        /// Gestisce gli ausiliari del Robot
        /// </summary>
        private static async Task AuxiliaryWorker(CancellationToken token)
        {
            // Lista di aggiornamenti da inviare al PLC
            List<(string key, bool value, string type)> updates = new List<(string, bool, string)>();

            #region Ingombri

            // Zone di ingombro
            var pickIngombroPose = ApplicationConfig.applicationsManager.GetPosition("pPickIngombro", "RM");
            var placeIngombroPose1 = ApplicationConfig.applicationsManager.GetPosition("pPlaceIngombro1", "RM");
            var placeIngombroPose2 = ApplicationConfig.applicationsManager.GetPosition("pPlaceIngombro2", "RM");
            var homePose = ApplicationConfig.applicationsManager.GetPosition("pHome", "RM");

            DescPose[] startPoints = new DescPose[]
            {
                new DescPose(homePose.x, homePose.y, homePose.z, homePose.rx, homePose.ry, homePose.rz),
                new DescPose(pickIngombroPose.x, pickIngombroPose.y, pickIngombroPose.z, pickIngombroPose.rx, pickIngombroPose.ry, pickIngombroPose.rz),
                new DescPose(placeIngombroPose1.x, placeIngombroPose1.y, placeIngombroPose1.z, placeIngombroPose1.rx, placeIngombroPose1.ry, placeIngombroPose1.rz),
                new DescPose(placeIngombroPose2.x, placeIngombroPose2.y, placeIngombroPose2.z, placeIngombroPose2.rx, placeIngombroPose2.ry, placeIngombroPose2.rz),
            };

            // Oggetto che rileva ingombro home
            double delta_ingombro_home = 100.0;
            checker_ingombro_home = new PositionChecker(delta_ingombro_home);

            // Oggetto che rileva ingombro pick
            double delta_ingombro_pick = 400.0;
            checker_ingombro_pick = new PositionChecker(delta_ingombro_pick);

            // Oggetto che rileva ingombro place pallet 1 [parallelepipedo]
            double lenght_pallet1 = 1000.0;
            double width_pallet1 = 1200.0;
            double height_pallet1 = 1600.0;
            checker_ingombro_place_pallet_1 = new PositionChecker(lenght_pallet1, width_pallet1, height_pallet1);

            // Oggetto che rileva ingombro place pallet 2 [parallelepipedo]
            double lenght_pallet2 = 1000.0;
            double width_pallet2 = 1200.0;
            double height_pallet2 = 1600.0;
            checker_ingombro_place_pallet_2 = new PositionChecker(lenght_pallet2, width_pallet2, height_pallet2);

            #endregion

            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (AlarmManager.isRobotConnected)
                    {
                        await CheckIsRobotEnable();
                        CheckRobotMode();
                        CheckCurrentToolAndUser();
                        CheckIsRobotInObstructionArea(startPoints, updates);
                    }

                    await Task.Delay(auxiliaryThreadRefreshPeriod, token);
                }

                token.ThrowIfCancellationRequested(); //Solleva eccezione per far andare in stop e non in completed
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskAuxiliaryWorkerName}: {ex}");
                throw;
            }
            finally
            {

            }

        }

        /// <summary>
        /// Thread ad alta priorità che tiene monitorato movimento robot e zone di ingombro
        /// </summary>
        private async static Task CheckHighPriority(CancellationToken token)
        {
            // Lista di aggiornamenti da inviare al PLC
            List<(string key, bool value, string type)> updates = new List<(string, bool, string)>();

            #region Safe zone

            // Dichiarazione del punto di safe
            var pSafeZone = ApplicationConfig.applicationsManager.GetPosition("pSafeZone", "RM");

            DescPose pointSafeZone = new DescPose(pSafeZone.x, pSafeZone.y, pSafeZone.z, pSafeZone.rx, pSafeZone.ry, pSafeZone.rz);

            // Oggetto che rileva safe zone
            double delta_safeZone = 300.0; // soglia
            checker_safeZone = new PositionChecker(delta_safeZone);

            #endregion

            checker_pos = new PositionChecker(5.0);

            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (robot != null && AlarmManager.isRobotConnected)
                    {
                        robot.GetActualTCPPose(flag, ref TCPCurrentPosition); // Leggo posizione robot TCP corrente
                        CheckIsRobotMoving(updates);
                        CheckIsRobotInSafeZone(pointSafeZone);
                        CheckIsRobotInPos();
                        CheckStatusRobot();
                    }

                    updates.Clear(); //Svuoto la lista di aggiornamento

                    await Task.Delay(highPriorityRefreshPeriod, token);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskHighPriorityName}: {ex}");
                throw;
            }
            finally
            {
                updates.Clear(); // Svuoto la lista di aggiornamento
            }
        }

        /// <summary>
        /// Thread che gestisce il controllo connessione plc e la scrittura degli aggiornamenti delle variabili
        /// </summary>
        /// <param name="token"></param>
        /// <returns></returns>
        private async static Task PlcComHandler(CancellationToken token)
        {
            DateTime now = DateTime.Now;
            long unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();
            DateTime dateTime = DateTime.Now;
            string formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

            Dictionary<string, object> alarmValues = new Dictionary<string, object>();
            Dictionary<string, string> alarmDescriptions = new Dictionary<string, string>
            {
                { "Safety NOK", "Ausiliari non pronti" },
                { "Modbus robot error", "Errore comunicazione modbus robot" },
                { "Robot Cycle Paused", "Ciclo robot in pausa" },
                { "Error plates full", "Teglie piene" },
                { "Check open gr.failed", "Controllo pinza aperta fallito" },
                { "Check pos_Dx gr. failed", "Controllo pinza chiusa fallito" },
                { "Robot fault present", "Errore robot" },
                { "US_Dx_Error", "Errore ultrasuono" },
                { "US_Dx_Enabled", "Ultrasuono abilitato" },
                { "US_Dx_Started", "Ultrasuono avviato" },
                { "US_Dx_Error_Disconnect", "Ultrasuono disconnesso" },
                { "Errore_Drive_Destro", "Mancata presa pinza robot" },
            };

            JointPos jPos = new JointPos(0, 0, 0, 0, 0, 0);

            try
            {
                while (!token.IsCancellationRequested)
                {
                    CheckRobotPosition(jPos);

                    GetPLCErrorCode(alarmValues, alarmDescriptions, now, unixTimestamp,
                        dateTime, formattedDate);

                    SendUpdatesToPLC();

                    await Task.Delay(plcComTaskRefreshPeriod, token);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskPlcComHandlerName}: {ex}");
                throw;
            }
            finally
            {

            }
        }

        /// <summary>
        /// Thread a priorità bassa che gestisce allarmi robot e PLC
        /// </summary>
        private async static Task CheckLowPriority(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    CheckPLCConnection();
                    GetRobotErrorCode();

                    await Task.Delay(lowPriorityRefreshPeriod, token);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskLowPriorityName}: {ex}");
                throw;
            }
            finally
            {

            }
        }

        /// <summary>
        /// Task asincrono che controlla se il robot è connesso invocando un metodo direttamente tramite il proxy (controllore).
        /// Non vengono usati metodi della libreria poichè gestiti male e bloccanti, una chiamata al diretto interessato funziona meglio
        /// e viene fatta senza bloccare il task.
        /// Nel caso fosse rilevata la disconnessione allora viene chiamato closeRPC e il task continua a cercare la riconnessione.
        /// Quando la riconnessione arriva allora prova a re istanziare il robot.
        /// </summary>
        /// <param name="token"></param>
        /// <returns></returns>
        private async static Task CheckRobotConnection(CancellationToken token)
        {
            const int MAX_FAILURE_ATTEMPTS = 2; // Tentativi consecutivi prima di dichiarare la disconnessione
            int consecutiveFailures = 0;

            try
            {
                //Istanzio il proxy che interfaccia il controllore in maniera diretta
                ICallSupervisor connectionProxy = XmlRpcProxyGen.Create<ICallSupervisor>();
                connectionProxy.Url = $"http://{RobotIpAddress}:20003/RPC2";
                connectionProxy.Timeout = connectionCheckMaxTimeout; // Timeout breve per non bloccare troppo a lungo.

                log.Warn("[Robot COM] Task di controllo connessione avviato.");

                while (!token.IsCancellationRequested)
                {
                    bool isProxyConnected;
                    try
                    {
                        // --- IL CONTROLLO DIRETTO SUL PROXY ---
                        // Eseguiamo la chiamata RPC su un thread del pool per non bloccare
                        // il nostro loop while nel caso in cui il timeout non funzioni bene.
                        await Task.Run(() => connectionProxy.GetRobotErrorCode());
                        isProxyConnected = true;
                    }
                    catch (Exception) // Qualsiasi eccezione (XmlRpcException, WebException) significa che non siamo connessi.
                    {
                        isProxyConnected = false;
                    }

                    if (isProxyConnected) //Connessione verificata
                    {
                        consecutiveFailures = 0;

                        if (!AlarmManager.isRobotConnected)
                        {
                            // Eravamo in stato "disconnesso", ma ora la rete è tornata.
                            // Forziamo comunque una riconnessione per essere sicuri che la libreria sia sana.
                            log.Warn("[Robot COM] Connessione al robot RISTABILITA.");

                            await AttemptReconnectToRobot(); // Tentiamo di ripristinare la libreria
                        }
                    }
                    else //Connessione assente
                    {
                        if (consecutiveFailures < MAX_FAILURE_ATTEMPTS)
                            consecutiveFailures++;

                        if (consecutiveFailures >= MAX_FAILURE_ATTEMPTS && AlarmManager.isRobotConnected)
                        {
                            // È la prima volta che rileviamo la disconnessione
                            log.Error("[Robot COM] Connessione al robot PERSA. Avvio tentativi di riconnessione...");
                            AlarmManager.isRobotConnected = false;
                            //RefresherTask.AddUpdate(PLCTagName.Emergency, 1, "INT16");

                            try { robot.CloseRPC(); } catch { } //Chiusura dei thread di libreria

                            // Generazione allarme bloccante
                            AlarmManager.blockingAlarm = true;

                            string id = "1";
                            string description = "Robot disconnesso.";

                            DateTime now = DateTime.Now;
                            long unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();
                            DateTime dateTime = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixTimestamp.ToString())).DateTime.ToLocalTime();
                            string formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                            string device = "Robot";
                            string state = "ON";

                            if (!IsAlarmAlreadySignaled(id))
                            {
                                CreateRobotAlarm(id, description, formattedDate, device, state);
                                MarkAlarmAsSignaled(id);
                                robotError = 1;
                            }
                        }
                    }

                    await Task.Delay(robotComTaskRefreshPeriod, token);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskCheckRobotConneciton}: {ex}");
                throw;
            }
            finally
            {

            }
        }

        /// <summary>
        /// Esegue controlli su modalità robot, task in uso e sceglie quali task fermare/partire
        /// </summary>
        /// <param name="token"></param>
        /// <returns></returns>
        private async static Task ApplicationTaskManager(CancellationToken token)
        {
            try
            {
                await Task.Delay(2000);

                while (!token.IsCancellationRequested)
                {
                    CheckCommandStart();
                    await CheckCommandGoToHome();

                    //CheckCommandRecordPoint();
                    CheckVelCommand();
                    CheckCloseGripper();
                    CheckCommandResetAlarms();

                    //SetRobotMode();
                    //ManageTasks();

                    await Task.Delay(applicationTaskManagerRefreshPeriod);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskApplicationManager}: {ex}");
                throw;
            }
            finally
            {

            }
        }

        /// <summary>
        /// Esegue controlli sui comandi safety: barriere->pause/resume e stop
        /// </summary>
        /// <param name="token"></param>
        /// <returns></returns>
        private async static Task SafetyTaskManager(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    CheckCommandStop();
                    await CheckPauseStatus();
                    CheckResumeStatus();

                    await Task.Delay(safetyTaskManagerRefreshPeriod);
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskSafetyManager}: {ex}");
                throw;
            }
            finally
            {

            }
        }

        #endregion

        #region Altri task

        public static int simulatedIndex = 0;

        /// <summary>
        /// Esegue metodo che gestisce routine di pick e di place
        /// </summary>
        public static async Task MainCycle(CancellationToken token)
        {
            #region Variabili necessarie per funzionamento ciclo

            // Reset condizione di stop ciclo
            stopCycleRoutine = false;

            // Reset richiesta di stop ciclo
            stopCycleRequested = false;

            // Reset step routine
            step = 0;

            // Segnale di pick
            int execPick;

            // Segnale di place
            int execPlace;

            // Consensi di pick
            int enableToPick;

            // Consensi di place
            int enableToPlace;

            #endregion

            // Aspetto che il metodo termini, ma senza bloccare il thread principale
            // La routine è incapsulata come 'async' per supportare futuri operatori 'await' nel caso ci fosse la necessità
            try
            {
                double[] workCollision = new double[] { 3, 5, 5, 8, 5, 5 };

                robot.SetAnticollision(0, workCollision, 1);

                // Fino a quando la condizione di stop routine non è true e non sono presenti allarmi bloccanti
                while (!stopCycleRoutine && !AlarmManager.blockingAlarm && !token.IsCancellationRequested)
                {
                    switch (step)
                    {
                        case 0:
                            #region Check richiesta interruzione ciclo
                            // In questo step scrivo al plc che il ciclo di main è stato avviato e passo subito allo step successivo

                            // Aggiorno la variabile globale e statica che scrivo al PLC nel metodo SendUpdatesToPLC 
                            // per informare il plc che il ciclo main è in esecuzione
                            CycleRun_Main = 1;

                            // Passaggio allo step 10
                            step = 10;

                            log.Info("[MAIN] attesa richiesta comandi da PLC");

                            break;

                        #endregion

                        case 10:
                            #region Check richiesta routine

                            // In questo step leggo dal plc se è arrivata una richiesta di pick o di place e se ci sono i consensi per procedere
                            // ai relativi step successivi

                            #region Place

                            // Get comando di place da plc
                            execPlace = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_Place));

                            // Get consensi di place da plc
                            enableToPlace = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.Enable_To_Place));

                            if (execPlace == 1) // Check richiesta di place routine
                            {
                                if (enableToPlace == 1) // Check consensi place
                                {
                                    step = 30; // Passaggio allo step dedicato al place
                                }
                            }

                            #endregion

                            #region Pick

                            // Get comando di pick da plc
                            execPick = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_Pick));

                            // Get consensi di pick da plc
                            enableToPick = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.Enable_To_Pick));

                            if (execPick == 1) // Check richiesta di pick routine
                            {
                                if (enableToPick == 1) // Check consensi pick
                                {
                                    step = 20; // Passaggio allo step dedicato al pick
                                }
                            }

                            #endregion

                            break;

                        #endregion

                        case 20:
                            #region Get punto di pick
                            // In questo step eseguo la get del punto di pick dal dizionario generato tramite database
                            // e controllo prima se il punto è presente nel dizionario e dopo se le coordinate sono valide
                            // verificando che tutte siano diverse da 0
                            
                            int boxValue = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_SelectedFormat));

                            log.Info($"[MAIN] Selected format pick -> {boxValue.ToString()}");

                            int box = ((boxValue / 100) * 100 + 1) % 1000;

                            if (box > 100 && box < 302) // Controllo non dinamico-------------------
                            {
                                // Get del punto di pick dal dizionario
                                var originalPick = ApplicationConfig.applicationsManager.GetPosition(box.ToString(), "RM");

                                // Creazione oggetto descPose contenente punto di pick
                                DescPose pick = new DescPose(
                                    originalPick.x,
                                    originalPick.y,
                                    originalPick.z,
                                    originalPick.rx,
                                    originalPick.ry,
                                    originalPick.rz
                                    );

                                // Se è la scatola 300x400x160 controllo che pick devo fare
                                if (box == 301 && (boxValue - 1) % 2 == 0)
                                    pick.rpy.rz = pick.rpy.rz * (-1);


                                // Se è la scatola 600x400x300 controllo che pick devo fare
                                if (box == 101)
                                {
                                    // 1) Calcolo la posizione da 0 a 4 (sono 5 scatole per livello)
                                    int u = (boxValue - 1) % 10;
                                    if (u == 0) u = 10;

                                    int pos = (u - 1) % 5;
                                    int level = (u - 1) / 5;

                                    bool invert;

                                    // 2) Regole di rotazioni in base al livello
                                    if (level % 2 == 0)
                                    {
                                        // Livelli pari: prime 2 normali, ultime 3 invertite
                                        invert = (pos >= 2);
                                    }
                                    else
                                    {
                                        // Livelli dispari: prime 3 invertite, ultime 2 normali
                                        invert = (pos < 3);
                                    }

                                    // 3) INVERSIONE DI DIREZIONE TRA LIVELLI
                                    if (invert)
                                    {
                                        // Se il livello è dispari → inverti la direzione dell'inversione
                                        if (level % 2 == 1)
                                            pick.rpy.rz = pick.rpy.rz * (+1);   // inversione "al contrario"
                                        else
                                            pick.rpy.rz = pick.rpy.rz * (-1);   // livello normale
                                    }
                                }



                                // Check su presenza del punto nel dizionario
                                if (originalPick != null)
                                {
                                    // Check validità del punto
                                    if (pick.tran.x != 0 && pick.tran.y != 0 && pick.tran.z != 0 && pick.rpy.rx != 0 && pick.rpy.ry != 0 && pick.rpy.rz != 0)
                                    {
                                        // Eseguo e attendo sia terminata la routine di pick
                                        //pickBox_cts = new CancellationTokenSource();

                                        // Avvio il task di pick solo se il task di place è terminato
                                        if (robotStatus != 1 || stepPlace != 0)
                                        {
                                            break;
                                        }
                                        else
                                        {
                                            await PickBox(token, pick);
                                            step = 10; // Riavvio del ciclo per controllare nuove richieste di pick o place
                                        }
                                    }
                                }
                                else // Se il punto non è presente nel dizionario o non ha coordinate valide
                                {
                                    log.Error("Punto di pick non presente nel dizionario"); // Stampa messaggio di errore
                                    step = 1001; // Passaggio allo step dedicato all'errore del pick
                                }
                            }
                            else
                            {
                                log.Error("Punto di pick non presente nel dizionario"); // Stampa messaggio di errore
                                step = 1001; // Passaggio allo step dedicato all'errore del pick
                            }

                            break;

                        #endregion

                        case 30:
                            #region Get numero pallet

                            int selectedFormat = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_SelectedFormat));
                            int numPallet = selectedFormat/1000;
                            log.Info($"[MAIN] Selected format place -> {selectedFormat.ToString()}");

                            if (numPallet == 1)
                            {
                                log.Info($"[MAIN] Pallet selezionato -> {numPallet.ToString()}");
                                step = 100;
                            }
                            else if (numPallet == 2)
                            {
                                log.Info($"[MAIN] Pallet selezionato -> {numPallet.ToString()}");
                                step = 200;
                            }
                            else
                            {
                                log.Info($"[MAIN] Pallet selezionato non valido.");
                                step = 1002;
                            }

                            break;

                        #endregion

                        case 100:
                            #region Avvio richiesta di place su pallet 1
                            // In questo step eseguo la get del punto di place dal dizionario generato tramite database
                            // e controllo prima se il punto è presente nel dizionario e dopo se le coordinate sono valide
                            // verificando che tutte siano diverse da 0

                            // Eseguo get del nome del punto di place che proviene dal plc.
                            // La codifica è:
                            // Migliata -> Numero pallet
                            // Centinaia -> Formato scatola
                            // Unità -> Numero scatola
                            // Es: 1101 -> Pallet 1, formato scatola 1, prima scatola
                            selectedFormat = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_SelectedFormat));

                            if (selectedFormat > 1100 && selectedFormat < 2302) // controllo non dinamico-----------------------------
                            {
                                // Eseguo get del punto di place dal dizionario tramite la codifica ricevuta dal plc
                                var place = ApplicationConfig.applicationsManager.GetPosition((selectedFormat).ToString(), "RM");

                                var firstPlace = ApplicationConfig.applicationsManager.GetPosition("1101", "RM");

                                double heightDelta = place.z - firstPlace.z;

                                string pIntPallet = "";

                                if (heightDelta > 1000)
                                {
                                    pIntPallet = "pIntPallet1_high";
                                }
                                else
                                {
                                    pIntPallet = "pIntPallet1_low";
                                }

                                ApplicationPositions pIntPlace = ApplicationConfig.applicationsManager.GetPosition(pIntPallet, "RM");
                                pIntPlace.rz = place.rz;

                                // Check su presenza del punto nel dizionario
                                if (place != null)
                                {
                                    // Check validità del punto
                                    if (place.x != 0 && place.y != 0 && place.z != 0 && place.rx != 0 && place.ry != 0 && place.rz != 0) // Se il punto è valido
                                    {
                                        // Avvio il task di place solo se il task di pick è terminato
                                        if (robotStatus != 1 || stepPick != 0)
                                        {
                                            break;
                                        }
                                        else
                                        {
                                            //placeBox_cts = new CancellationTokenSource();
                                            await PlaceBoxPallet1(token, place, pIntPlace); // Eseguo e attendo sia terminata la routine di place
                                            step = 10; // Riavvio del ciclo per controllare nuove richieste di pick o place
                                        }
                                    }
                                }
                                else // Se il punto non è presente nel dizionario o non ha coordinate valide
                                {
                                    log.Error("Punto di place non presente nel dizionario"); // Stampa messaggio di errore
                                    step = 1002; // Passaggio allo step dedicato all'errore del place
                                }
                            }
                            else
                            {
                                log.Error("Punto di place non presente nel dizionario"); // Stampa messaggio di errore
                                step = 1002; // Passaggio allo step dedicato all'errore del place
                            }

                            break;
                        #endregion

                        case 200:
                            #region Avvio richiesta di place su pallet 2
                            // In questo step eseguo la get del punto di place dal dizionario generato tramite database
                            // e controllo prima se il punto è presente nel dizionario e dopo se le coordinate sono valide
                            // verificando che tutte siano diverse da 0

                            // Eseguo get del nome del punto di place che proviene dal plc.
                            // La codifica è:
                            // Migliata -> Numero pallet
                            // Centinaia -> Formato scatola
                            // Unità -> Numero scatola
                            // Es: 1101 -> Pallet 1, formato scatola 1, prima scatola
                            selectedFormat = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_SelectedFormat));

                            if (selectedFormat > 1100 && selectedFormat < 2381) // controllo non dinamico-----------------------------
                            {
                                // Eseguo get del punto di place dal dizionario tramite la codifica ricevuta dal plc
                                var place = ApplicationConfig.applicationsManager.GetPosition((selectedFormat).ToString(), "RM");

                                var firstPlace = ApplicationConfig.applicationsManager.GetPosition("1101", "RM");

                                double heightDelta = place.z - firstPlace.z;

                                string pIntPallet = "";

                                if (heightDelta > 1000)
                                {
                                    pIntPallet = "pIntPallet2_high";
                                }
                                else
                                {
                                    pIntPallet = "pIntPallet2_low";
                                }

                                ApplicationPositions pIntPlace = ApplicationConfig.applicationsManager.GetPosition(pIntPallet, "RM");
                                pIntPlace.rz = place.rz;

                                // Check su presenza del punto nel dizionario
                                if (place != null)
                                {
                                    // Check validità del punto
                                    if (place.x != 0 && place.y != 0 && place.z != 0 && place.rx != 0 && place.ry != 0 && place.rz != 0) // Se il punto è valido
                                    {
                                        // Avvio il task di place solo se il task di pick è terminato
                                        if (robotStatus != 1 || stepPick != 0)
                                        {
                                            break;
                                        }
                                        else
                                        {
                                            await PlaceBoxPallet2(token, place, pIntPlace); // Eseguo e attendo sia terminata la routine di place
                                            step = 10; // Riavvio del ciclo per controllare nuove richieste di pick o place
                                        }
                                    }
                                }
                                else // Se il punto non è presente nel dizionario o non ha coordinate valide
                                {
                                    log.Error("Punto di place non presente nel dizionario"); // Stampa messaggio di errore
                                    step = 1002; // Passaggio allo step dedicato all'errore del place
                                }
                            }
                            else
                            {
                                log.Error("Punto di place non presente nel dizionario"); // Stampa messaggio di errore
                                step = 1002; // Passaggio allo step dedicato all'errore del place
                            }

                            break;
                        #endregion

                        case 1001:
                            #region Errore punto di pick
                            // In questa fase stampiamo semplicemente l'errore relativo al punto di pick sul log

                            break;

                        #endregion

                        case 1002:
                            #region Errore punto di place
                            // In questa fase stampiamo semplicemente l'errore relativo al punto di place sul log

                            break;

                            #endregion
                    }

                    await Task.Delay(50); // Delay routine
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskMainCycle}: {ex}");
                throw;
            }
            finally
            {
                //if(pickBox_cts != null)
                //{
                //    pickBox_cts.Cancel();
                //}
                //if(placeBox_cts != null)
                //{
                //    placeBox_cts.Cancel();
                //}
            }
        }

        /// <summary>
        /// Esegue il pick della scatola
        /// </summary>
        /// <returns></returns>
        public static async Task PickBox(CancellationToken token, DescPose pick)
        {
            float slowAcc = acc * 0.66f;
            float slowVel = vel * 0.66f;
            #region Dichiarazione punti routine

            stepPick = 0; // Step ciclo di pick
            stopPickRoutine = false; // Segnale di stop della pick routine
            int movementResult; // Risultato del movimento del Robot

            #region Punto home

            var home = ApplicationConfig.applicationsManager.GetPosition("1", "RM");
            JointPos jointPosHome = new JointPos(0,0,0,0,0,0);
            DescPose descPosHome = new DescPose(home.x, home.y, home.z, home.rx, home.ry, home.rz);
            robot.GetInverseKin(0, descPosHome, -1, ref jointPosHome);

            #endregion

            #region Punto di pick

            int xOffset = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.OFFSET_Pick_X));
            int yOffset = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.OFFSET_Pick_Y));
            int zOffset = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.OFFSET_Pick_Z));
            //int xOffset = 0;
            //int yOffset = 0;
            //int zOffset = 0;

            JointPos jointPosPick = new JointPos(0, 0, 0, 0, 0, 0);
            //var pick = ApplicationConfig.applicationsManager.GetPosition((Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_SelectedFormat)) % 1000).ToString(), "RM");
            DescPose descPosPick = new DescPose(pick.tran.x, pick.tran.y, pick.tran.z, pick.rpy.rx, pick.rpy.ry, pick.rpy.rz);
            robot.GetInverseKin(0, descPosPick, -1, ref jointPosPick);

            #endregion

            #region Punto avvicinamento pick

            JointPos jointPosApproachPick = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosApproachPick = new DescPose(pick.tran.x, pick.tran.y, pick.tran.z + 200, pick.rpy.rx, pick.rpy.ry, pick.rpy.rz);
            robot.GetInverseKin(0, descPosApproachPick, -1, ref jointPosApproachPick);

            #endregion

            #endregion

            #region Parametri movimento

            DescPose offset = new DescPose(0, 0, 0, 0, 0, 0); // Nessun offset
            ExaxisPos epos = new ExaxisPos(0, 0, 0, 0); // Nessun asse esterno
            byte offsetFlag = 0; // Flag per offset (0 = disabilitato)

            #endregion

            int valve1_value = 0; // Valore comando valvola 1
            int vac1_value = 0; // Valore vacuostato 1
            bool anyValve = false; // A true se c'è almeno una valvola attiva

            try
            {
                // Aspetto che il metodo termini, ma senza bloccare il thread principale
                // La routine è incapsulata come 'async' per supportare futuri operatori 'await' nel caso ci fosse la necessità
                // Fino a quando la condizione di stop routine non è true e non sono presenti allarmi bloccanti
                while (!stopPickRoutine && !AlarmManager.blockingAlarm && !token.IsCancellationRequested)
                {
                    switch (stepPick)
                    {
                        case 0:
                            #region Movimento a punto di Pick

                            log.Info("[PICK] invio punto di pick");

                            // In questo step avviso il plc che il ciclo di pick è avviato, eseguo i punti
                            // di avvicinamento pick, pick e imposto come ending point il punto di pick
                            // per il controllo del metodo di inPosition

                            // Aggiorno la variabile globale e statica che scrivo al PLC nel metodo SendUpdatesToPLC 
                            // per informare il plc che il ciclo pick è in esecuzione
                            CycleRun_Pick = 1;

                            inPosition = false; // Reset inPosition

                            // Invio punto di avvicinamento Pick
                           // blendT = 200;
                            //movementResult = robot.MoveCart(descPosApproachPick, tool, user, vel, acc, ovl, blendT, config);

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosApproachPick, descPosApproachPick, tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);

                            GetRobotMovementCode(movementResult); // Get del risultato del movimento del robot

                            //movementResult = robot.MoveCart(descPosPick, tool, user, vel, acc, ovl, blendT, config);
                            //GetRobotMovementCode(movementResult); // Get del risultato del movimento del robot

                            // Invio punto di pick
                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPick, descPosPick, tool, user, slowVel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult); // Get del risultato del movimento del robot

                            endingPoint = descPosPick; // Assegnazione endingPoint

                            stepPick = 20; // Passaggio allo step successivo

                            break;

                        #endregion

                        case 10:
                            #region Delay per calcolo in position punto di pick
                            // In questo step applico un leggero ritardo per facilitare
                            // calcolo dell'inPosition

                            await Task.Delay(100); // Ritardo di 500ms

                            stepPick = 20; // Passaggio allo step successivo

                            break;

                        #endregion

                        case 20:
                            #region Attesa inPosition punto di Pick
                            // In questo step attendo che il robot arrivi nella posizione di pick

                            //if (robotStatus == 1) // Se il Robot è arrivato in posizione di Pick
                            if (inPosition)
                            {
                                valve1_value = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_MAN_closeGripper_1));

                                if (valve1_value == 1)
                                {
                                    robot.SetDO(0, 1, 0, 0);
                                    anyValve = true;
                                }

                                if (anyValve)
                                    stepPick = 30; // Passaggio allo step successivo
                            }

                            break;

                        #endregion

                        case 30:
                            #region Check presa ventosa

                            anyValve = false; // Reset presenza valvola attiva

                            vac1_value = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.Vacuostato_OK_1));
                            if (vac1_value == 1)
                                stepPick = 40;
                            else
                                break;

                            break;

                        #endregion

                        case 40:
                            #region Movimento a punto di Home

                            log.Info("[PICK] ritorno a home");

                            inPosition = false; // Reset inPosition

                            // Invio punto allontanamento pick
                            //movementResult = movementResult = robot.MoveCart(descPosApproachPick, tool, user, vel, acc, ovl, blendT, config); // Invio punto di Home
                            blendR = 100;
                            movementResult = robot.MoveL(jointPosApproachPick, descPosApproachPick, tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            endingPoint = descPosApproachPick;

                            stepPick = 45;

                            break;

                        #endregion

                        case 42:
                            #region Attesa robot fermo

                            //if (robotStatus == 1) // Se è arrivato in home termino la routine
                            if(inPosition)
                            {
                                stepPick = 45;
                            }

                            break;

                        #endregion

                        case 45:
                            #region Movimento a punto di home

                            // Invio punto di home
                            //blendT = 500;
                            //movementResult = robot.MoveCart(descPosHome, tool, user, vel, acc, ovl, blendT, config); // Invio punto di Home


                            blendR = 40;
                            movementResult = robot.MoveL(jointPosHome, descPosHome, tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);

                            GetRobotMovementCode(movementResult);

                            stepPick = 50;

                            break;

                        #endregion

                        case 50:
                            #region Attesa inPosition punto di Home

                            if (isInPositionHome) // Se è arrivato in home termino la routine
                            {
                               // await Task.Delay(500);
                                stepPick = 99;
                            }

                            break;

                        #endregion

                        case 99:
                            #region Attesa reset comando di pick

                            int pickSignal = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_Pick)); // Get segnale di place

                            if (pickSignal == 0) // Se è stato resettato, termino la routine
                            {
                                stepPick = 0;
                                CycleRun_Pick = 0;
                                stopPickRoutine = true;
                            }

                            #endregion

                            break;
                    }

                    await Task.Delay(50); // Delay routine
                }
                token.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {nameof(PickBox)}: {ex}");
                throw;
            }
            finally
            {
                //pickBox_cts.Dispose();
                //pickBox_cts = null;
            }
        }

        /// <summary>
        /// Esegue il place della scatola sul pallet 1
        /// </summary>
        /// <returns></returns>
        public static async Task PlaceBoxPallet1(CancellationToken token, ApplicationPositions place, ApplicationPositions pIntPlace)
        {
            #region Parametri movimenti

            stepPlace = 0; // Step ciclo di place
            stopPlaceRoutine = false; // Segnale di stop della place routine
            int movementResult = 0; // Risultato del movimento del Robot
            float slowAcc = acc * 0.66f;
            float slowVel = vel * 0.66f;
            DescPose offset = new DescPose(0, 0, 0, 0, 0, 0); // Nessun offset
            ExaxisPos epos = new ExaxisPos(0, 0, 0, 0); // Nessun asse esterno
            byte offsetFlag = 0; // Flag per offset (0 = disabilitato)

            #endregion

            #region Dichiarazione dei punti

            #region Punto home

            var home = ApplicationConfig.applicationsManager.GetPosition("1", "RM");
            JointPos jointPosHome = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosHome = new DescPose(home.x, home.y, home.z, home.rx, home.ry, home.rz);
            robot.GetInverseKin(0, descPosHome, -1, ref jointPosHome);

            #endregion

            #region Punto di place

            JointPos jointPosPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPlace = new DescPose(place.x, place.y, place.z, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPlace, -1, ref jointPosPlace);

            #endregion

            #region Punto pre avvicinamento place

            JointPos jointPosPreApproachPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPreApproachPlace = new DescPose(place.x - 100, place.y - 100, pIntPlace.z, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPreApproachPlace, -1, ref jointPosPreApproachPlace);

            #endregion

            #region Punto avvicinamento place

            JointPos jointPosApproachPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosApproachPlace = new DescPose(place.x - 100, place.y - 100, place.z + 200, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosApproachPlace, -1, ref jointPosApproachPlace);

            #endregion

            #region Punto pre place

            JointPos jointPosPrePlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPrePlace = new DescPose(place.x, place.y, place.z + 30, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPrePlace, -1, ref jointPosPrePlace);

            #endregion

            #region Punto post place

            JointPos jointPosPostPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPostPlace = new DescPose(place.x, place.y, place.z + 200, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPostPlace, -1, ref jointPosPostPlace);

            #endregion

            #region Punto intermedio place

            JointPos jointPosIntPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosIntPlace = new DescPose(pIntPlace.x, pIntPlace.y, pIntPlace.z, pIntPlace.rx, pIntPlace.ry, pIntPlace.rz);
            robot.GetInverseKin(0, descPosIntPlace, -1, ref jointPosIntPlace);

            #endregion

            #endregion

            try
            {
                // Fino a quando la condizione di stop routine non è true e non sono presenti allarmi bloccanti
                while (!stopPlaceRoutine && !AlarmManager.blockingAlarm && !token.IsCancellationRequested)
                {
                    switch (stepPlace)
                    {
                        case 0:
                            #region Movimento a punto di place

                            log.Info("[PLACE PALLET 1] invio punto di place");

                            CycleRun_Place = 1; // Bit di avvio ciclo di place

                            inPosition = false; // Reset inPosition

                            #region Movimento (MoveJ) a punto intermedio

                            blendT = 500;
                            robot.MoveJ(jointPosIntPlace,descPosIntPlace,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveJ) a punto di pre-avvicinamento place

                            blendT = 500;
                            robot.MoveJ(jointPosPreApproachPlace, descPosPreApproachPlace,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di avvicinamento place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosApproachPlace, descPosApproachPlace, 
                                tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di pre place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPrePlace, descPosPrePlace, tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPlace, descPosPlace, tool, user, slowVel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            endingPoint = descPosPlace; // Assegnazione endingPoint

                            stepPlace = 20;

                            break;

                        #endregion

                        case 20:
                            #region Attesa inPosition punto di Place

                            log.Info("[PLACE PALLET 1] Attesa inPosition punto di Place");

                            if (inPosition)
                            {
                                robot.SetDO(0, 0, 0, 0); // Disattivazione vuoto

                                stepPlace = 30;
                            }

                            break;

                        #endregion

                        case 30:
                            #region Check rilascio ventosa

                            log.Info("[PLACE PALLET 1] check rilascio ventosa");

                            // Get del valore del vacuostato dal PLC
                            int vac_value = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.Vacuostato_OK_1));

                            if (vac_value == 0)
                            {
                                await Task.Delay(500);
                                stepPlace = 40;
                            }
                            else
                            {
                                break;
                            }

                            break;

                        #endregion

                        case 40:
                            #region Ritorno in home

                            log.Info("[PLACE PALLET 1] ritorno in home");

                            inPosition = false; // Reset inPosition

                            #region Movimento (MoveL) a punto di pre place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPostPlace, descPosPostPlace, 
                                tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di pre place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPreApproachPlace, descPosPreApproachPlace, 
                                tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveJ) a punto di pre place

                            blendT = 500;
                            robot.MoveJ(jointPosIntPlace, descPosIntPlace,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveJ) a punto di pre place

                            blendT = 500;
                            robot.MoveJ(jointPosHome, descPosHome,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            stepPlace = 50;

                            break;

                        #endregion

                        case 50:
                            #region Attesa inPosition punto di Home

                            log.Info("[PLACE PALLET 1] attesa inPosition punto di Home");

                            if (isInPositionHome) // Se è arrivato in home termino la routine
                            {
                                stepPlace = 99;
                            }

                            break;

                        #endregion

                        case 99:
                            #region Attesa reset comando di place

                            log.Info("[PLACE PALLET 1] attesa reset comando di place");

                            int placeSignal = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_Place)); // Get segnale di place

                            if (placeSignal == 0) // Se è stato resettato, termino la routine
                            {
                                stepPlace = 0;
                                CycleRun_Place = 0;
                                stopPlaceRoutine = true;
                            }

                            #endregion

                            break;

                    }
                   

                    await Task.Delay(50); // Delay routine
                }
                token.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {nameof(PlaceBoxPallet1)}: {ex}");
                throw;
            }
            finally
            {   }
        }

        /// <summary>
        /// Esegue il place della scatola su pallet 2
        /// </summary>
        /// <returns></returns>
        public static async Task PlaceBoxPallet2(CancellationToken token, ApplicationPositions place, ApplicationPositions pIntPlace)
        {
            #region Parametri movimenti

            float slowAcc = acc * 0.66f;
            float slowVel = vel * 0.66f;
            stepPlace = 0; // Step ciclo di place
            int movementResult = 0; // Risultato del movimento del Robot
            stopPlaceRoutine = false; // Segnale di stop della place routine
            DescPose offset = new DescPose(0, 0, 0, 0, 0, 0); // Nessun offset
            ExaxisPos epos = new ExaxisPos(0, 0, 0, 0); // Nessun asse esterno
            byte offsetFlag = 0; // Flag per offset (0 = disabilitato)

            #endregion

            #region Dichiarazione dei punti

            #region Punto home

            var home = ApplicationConfig.applicationsManager.GetPosition("1", "RM");
            JointPos jointPosHome = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosHome = new DescPose(home.x, home.y, home.z, home.rx, home.ry, home.rz);
            robot.GetInverseKin(0, descPosHome, -1, ref jointPosHome);

            #endregion

            #region Punto di place

            JointPos jointPosPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPlace = new DescPose(place.x, place.y, place.z, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPlace, -1, ref jointPosPlace);

            #endregion

            #region Punto pre avvicinamento place

            JointPos jointPosPreApproachPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPreApproachPlace = new DescPose(place.x + 100, place.y - 100, pIntPlace.z, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPreApproachPlace, -1, ref jointPosPreApproachPlace);

            #endregion

            #region Punto avvicinamento place

            JointPos jointPosApproachPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosApproachPlace = new DescPose(place.x + 100, place.y - 100, place.z + 200, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosApproachPlace, -1, ref jointPosApproachPlace);

            #endregion

            #region Punto pre place

            JointPos jointPosPrePlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPrePlace = new DescPose(place.x, place.y, place.z + 30, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPrePlace, -1, ref jointPosPrePlace);

            #endregion

            #region Punto post place

            JointPos jointPosPostPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosPostPlace = new DescPose(place.x, place.y, place.z + 200, place.rx, place.ry, place.rz);
            robot.GetInverseKin(0, descPosPostPlace, -1, ref jointPosPostPlace);

            #endregion

            #region Punto intermedio place

            JointPos jointPosIntPlace = new JointPos(0, 0, 0, 0, 0, 0);
            DescPose descPosIntPlace = new DescPose(pIntPlace.x, pIntPlace.y, pIntPlace.z, pIntPlace.rx, pIntPlace.ry, pIntPlace.rz);
            robot.GetInverseKin(0, descPosIntPlace, -1, ref jointPosIntPlace);

            #endregion

            #endregion

            try
            {
                // Fino a quando la condizione di stop routine non è true e non sono presenti allarmi bloccanti
                while (!stopPlaceRoutine && !AlarmManager.blockingAlarm && !token.IsCancellationRequested)
                {
                    switch (stepPlace)
                    {
                        case 0:
                            #region Movimento a punto di place

                            log.Info("[PLACE PALLET 2] invio punto di place");

                            CycleRun_Place = 1; // Bit di avvio ciclo di place

                            inPosition = false; // Reset inPosition

                            #region Movimento (MoveJ) a punto intermedio

                            blendT = 500;
                            robot.MoveJ(jointPosIntPlace, descPosIntPlace,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveJ) a punto di pre-avvicinamento place

                            blendT = 500;
                            robot.MoveJ(jointPosPreApproachPlace, descPosPreApproachPlace,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di avvicinamento place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosApproachPlace, descPosApproachPlace,
                                tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di pre place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPrePlace, descPosPrePlace, tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPlace, descPosPlace, tool, user, slowVel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            endingPoint = descPosPlace; // Assegnazione endingPoint

                            stepPlace = 20;

                            break;

                        #endregion

                        case 20:
                            #region Attesa inPosition punto di Place

                            log.Info("[PLACE PALLET 2] Attesa inPosition punto di Place");

                            if (inPosition)
                            {
                                robot.SetDO(0, 0, 0, 0); // Disattivazione vuoto

                                stepPlace = 30;
                            }

                            break;

                        #endregion

                        case 30:
                            #region Check rilascio ventosa

                            log.Info("[PLACE PALLET 2] check rilascio ventosa");

                            // Get del valore del vacuostato dal PLC
                            int vac_value = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.Vacuostato_OK_1));

                            if (vac_value == 0)
                            {
                                await Task.Delay(500);
                                stepPlace = 40;
                            }
                            else
                            {
                                break;
                            }

                            break;

                        #endregion

                        case 40:
                            #region Ritorno in home

                            log.Info("[PLACE PALLET 2] ritorno in home");

                            inPosition = false; // Reset inPosition

                            #region Movimento (MoveL) a punto di pre place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPostPlace, descPosPostPlace,
                                tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveL) a punto di pre place

                            blendR = 100;
                            movementResult = robot.MoveL(jointPosPreApproachPlace, descPosPreApproachPlace,
                                tool, user, vel, slowAcc, ovl, blendR, epos, 0, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveJ) a punto di pre place

                            blendT = 500;
                            robot.MoveJ(jointPosIntPlace, descPosIntPlace,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            #region Movimento (MoveJ) a punto di pre place

                            blendT = 500;
                            robot.MoveJ(jointPosHome, descPosHome,
                                tool, user, slowVel, slowAcc, ovl, epos, blendT, offsetFlag, offset);
                            GetRobotMovementCode(movementResult);

                            #endregion

                            stepPlace = 50;

                            break;

                        #endregion

                        case 50:
                            #region Attesa inPosition punto di Home

                            log.Info("[PLACE PALLET 2] attesa inPosition punto di Home");

                            if (isInPositionHome) // Se è arrivato in home termino la routine
                            {
                                stepPlace = 99;
                            }

                            break;

                        #endregion

                        case 99:
                            #region Attesa reset comando di place

                            log.Info("[PLACE PALLET 2] attesa reset comando di place");

                            int placeSignal = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_Place)); // Get segnale di place

                            if (placeSignal == 0) // Se è stato resettato, termino la routine
                            {
                                stepPlace = 0;
                                CycleRun_Place = 0;
                                stopPlaceRoutine = true;
                            }

                            #endregion

                            break;

                    }

                    await Task.Delay(50); // Delay routine
                }
                token.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {nameof(PlaceBoxPallet2)}: {ex}");
                throw;
            }
            finally
            {   }
        }

        /// <summary>
        /// Routine di go to home position
        /// </summary>
        /// <returns></returns>
        public static async Task HomeRoutine(CancellationToken token)
        {
            // Get del punto di home
            var restPose = ApplicationConfig.applicationsManager.GetPosition("1", "RM");
            DescPose pHome = new DescPose(restPose.x, restPose.y, restPose.z, restPose.rx, restPose.ry, restPose.rz);

            DescPose pApproach = new DescPose(TCPCurrentPosition.tran.x, TCPCurrentPosition.tran.y, restPose.z,
                TCPCurrentPosition.rpy.rx, TCPCurrentPosition.rpy.ry, TCPCurrentPosition.rpy.rz);

            stopHomeRoutine = false; // Reset segnale di stop ciclo home
            stepHomeRoutine = 0; // Reset degli step della HomeRoutine

            try
            {
                if (!frameManager.ChangeRobotFrame("frNastro"))
                    throw new Exception("Il comando per il cambio di frame ha generato un errore");

                if (!toolManager.ChangeRobotTool("tVentosa"))
                    throw new Exception("Il comando per il cambio di tool ha generato un errore");

                while (!stopHomeRoutine && !token.IsCancellationRequested) // Fino a quando non termino la home routine
                {
                    switch (stepHomeRoutine)
                    {
                        case 0:
                            #region Cancellazione coda Robot e disattivazione tasti applicazione
                            CycleRun_Home = 1;

                            SetHomeRoutineSpeed();
                            await Task.Delay(1000);

                            stepHomeRoutine = 5;

                            break;

                        #endregion

                        case 5:
                            #region Movimento a punto di approach home
                            try
                            {
                                GoToApproachHomePosition(pApproach);
                                endingPoint = pApproach;
                                GoToSafePoint();

                                stepHomeRoutine = 6;
                            }
                            catch (Exception e)
                            {
                                log.Error("Errore durante movimento robot : " + e.Message);
                                throw;
                            }
                            break;
                        #endregion

                        case 6:
                            #region Attesa in position approach home

                            if (inPosition)
                                stepHomeRoutine = 10;

                            break;
                        #endregion

                        case 10:

                            #region Movimento a punto di home
                            try
                            {
                                //MoveRobotToSafePosition();
                                GoToHomePosition();
                                endingPoint = pHome;

                                stepHomeRoutine = 20;
                            }
                            catch (Exception e)
                            {
                                log.Error("Errore durante movimento robot : " + e.Message);
                                throw;
                            }

                            break;

                        #endregion

                        case 20:
                            #region Attesa inPosition home

                            if (inPosition)
                            {
                                stepHomeRoutine = 99;
                                log.Info("[HOME] robot arrivato in home position");
                            }

                            break;

                        #endregion

                        case 99:
                            #region Termine ciclo e riattivazione tasti applicazione e tasto home 

                            int homeStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_GoHome));

                            if (homeStatus == 0)
                            {
                                ResetHomeRoutineSpeed();

                                CycleRun_Home = 0;
                                stepHomeRoutine = 0;
                                stopHomeRoutine = true;
                            }
                            break;

                            #endregion
                    }

                    await Task.Delay(100); // Delay routine
                }
                token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error($"[TASK] {TaskHomeRoutine}: {ex}");
                throw;
            }
            finally
            {
                //previousHomeCommandStatus = false;   // viene resettato da plc il comando dopo 20 secondi
            }
        }
        #endregion

        #endregion

        #region Comandi interfaccia

        private static void CheckCloseGripper()
        {
            if(!isAutomaticMode)
            {
                int gripperStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_MAN_closeGripper_1));
                bool isDO0_On = false;

                int do_state_h = 0;
                int do_state_l = 0;

                int errCode = 0;

                // Chiama il metodo della libreria per ottenere entrambi i registri
                int result = robot.GetDO(ref do_state_h, ref do_state_l);

                if (result == 0)
                {
                    TryGetSingleDOState(0, out isDO0_On, do_state_h, do_state_l);
                }

                #region Valvola 1
                if (gripperStatus == 1 && !isDO0_On)
                {
                    log.Warn("Richiesto comando di start vuoto valvola 1");
                    previousGripperStatus = true;
                    errCode = robot.SetDO(0, 1, 0, 0);
                    log.Warn("Comando di start vuoto valvola 1 completato");
                }
                else if (gripperStatus == 0 && isDO0_On)
                {
                    log.Warn("Richiesto comando di stop vuoto valvola 1");
                    previousGripperStatus = false;
                    errCode = robot.SetDO(0, 0, 0, 0);
                    log.Warn("Comando di stop vuoto valvola 1 completato");
                }
                #endregion
            }
            /*
            int gripperStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_MAN_closeGripper_1));
            if (gripperStatus == 1 && !previousGripperStatus) //Chiusura 
            {
                log.Warn("Richiesto comando chiusura ventose");

                previousGripperStatus = true;
                robot.SetDO(0, 1, 0, 0);
                //int h = 0, i = 0;
                //robot.GetDO(ref h,ref i);
                //log.Info($"H: {h}, I: {i}");
                log.Warn("Comando chiusura ventose completato");
            }
            else if(gripperStatus == 0 && previousGripperStatus) //Apertura
            {
                log.Warn("Richiesto comando apertura ventose");

                previousGripperStatus = false;
                robot.SetDO(0, 0, 0, 0);
                //int h = 0, i = 0;
                //robot.GetDO(ref h, ref i);
                //log.Info($"H: {h}, I: {i}");
                log.Warn("Comando apertura ventose completato");
            }*/
        }

        /// <summary>
        /// Gestione comando di stop derivante da plc
        /// </summary>
        private static void CheckCommandStop()
        {
            // Get valore variabile di stop ciclo robot
            int stopStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_StopCicloAuto));

            if (stopStatus == 1 && previousStopCommandStatus != 1)
            {
                log.Warn("Richiesto comando STOP");

                stopCycleRoutine = true; // Alzo segnale di stop ciclo main
                CycleRun_Main = 0; // Segnalo interruzione ciclo main
                step = 0; // reset step ciclo main

                stopHomeRoutine = true; // Alzo segnale di stop ciclo home
                CycleRun_Home = 0; // Segnalo interruzione ciclo home
                stepHomeRoutine = 0; // reset step ciclo home

                stopPickRoutine = true; // Alzo segnale di stop ciclo pick
                CycleRun_Pick = 0; // Segnalo interruzione ciclo pick
                stepPick = 0; // reset step ciclo pick

                stopPlaceRoutine = true; // Alzo segnale di stop ciclo place
                CycleRun_Place = 0; // Segnalo interruzione ciclo place
                stepPlace = 0; // reset step ciclo place

                //robot.PauseMotion(); 
                //PauseMotion(); // Invio comando di pausa al robot
                //await Task.Delay(200); // Leggero ritardo per stabilizzare il robot
                //robot.StopMotion(); 
                StopMotion(); // Stop Robot con conseguente cancellazione di coda di punti

                previousStopCommandStatus = 1;

                log.Warn("Comando STOP eseguito");
            }
            else if (stopStatus == 0)
            {
                previousStopCommandStatus = 0;
            }
        }

        /// <summary>
        /// Esegue check su cambio velocità derivante dal plc
        /// </summary>
        private static void CheckVelCommand()
        {
            // Get valore variabile di stop ciclo robot
            int velocity = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_OverrideAuto));

            // Check su cambio di stato
            if (velocity != previousVel && velocity >= 1 && velocity <= 100)
            {
                log.Info("[Override speed] Richiesto comando cambio override speed da: " + previousVel + " a : " + velocity);

                RobotDAO.SetRobotVelocity(ConnectionString, Convert.ToInt16(velocity));
                RobotDAO.SetRobotAcceleration(ConnectionString, Convert.ToInt16(velocity));

                //Invoco metodo per cambiare etichetta velocità in homePage
                RobotVelocityChanged?.Invoke(velocity, EventArgs.Empty);

                // Aggiornamento della velocità precendete
                previousVel = velocity;

                log.Info("[Override speed] Comando cambio override speed completato");
            }
        }

        /// <summary>
        /// Check su comando di start derivante da plc
        /// </summary>
        private static void CheckCommandStart()
        {
            // Get valore variabile di avvio ciclo robot
            int startStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_StartCicloAuto));

            // Get valore variabile di stop ciclo robot
            int stopStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_StopCicloAuto));

            // Check su cambio di stato
            if (Convert.ToBoolean(startStatus) != previousStartCommandStatus)
            {
                log.Warn("Richiesto comando START");

                if (startStatus == 1 && stopStatus != 1) // Start
                {
                    // Controllo che il robot sia in automatico
                    if (!isAutomaticMode)
                    {
                        log.Warn("Tenativo di avvio ciclo con robot non in modalità automatica");
                        return;
                    }
                    // Controllo che sia stato selezionato il formato di pallet e scatola
                    if (larghezzaPallet == 0 || larghezzaScatola == 0) // aggiungi livello, scatola, rotazione 
                    {
                        log.Error("Nessun formato pallet e/o scatola selezionato");
                        return;
                    }
                    // Setto della velocità del Robot dalle sue proprietà memorizzate sul database
                    if (robotProperties.Speed > 1)
                    {
                        int speed = robotProperties.Speed;
                        //robot.SetSpeed(speed);
                        SetRobotSpeed(speed);
                        log.Info($"Velocità Robot: {speed}");
                    }
                    // Se il Robot non è in movimento 
                    if (!AlarmManager.isRobotMoving) 
                    {
                        taskManager.AddAndStartTask(TaskMainCycle, MainCycle, TaskType.LongRunning, false);
                        EnableButtonCycleEvent?.Invoke(0, EventArgs.Empty);
                    }
                    else // Se il Robot è in movimento
                    {
                        log.Error("Impossibile inviare nuovi punti al Robot. Robot in movimento");
                    }
                }
                else // Stop
                {
                    stopCycleRequested = true;  // Valutare se alzare un bit o fermare subito il robot
                    EnableButtonCycleEvent?.Invoke(1, EventArgs.Empty);
                }

                previousStartCommandStatus = startStatus > 0;
            }
            else if(!Convert.ToBoolean(startStatus))
            {
                previousStartCommandStatus = false;
            }
        }

        /// <summary>
        /// Check su comando di stop derivante da plc
        /// </summary>
        private static async Task CheckCommandGoToHome()
        {
            int homeStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_GoHome));

            if (homeStatus == 1 && !previousHomeCommandStatus) // Go to home
            {
                log.Warn("[HOME] Richiesto comando GO TO HOME");
                previousHomeCommandStatus = true;
                taskManager.AddAndStartTask(TaskHomeRoutine, HomeRoutine, TaskType.Default, false);
            }
            else if (homeStatus == 0)
            {
                previousHomeCommandStatus = false; // reset status
            }

            await Task.Delay(5);
        }

        /// <summary>
        /// Check su accesso barriere
        /// </summary>
        private static async Task CheckPauseStatus()
        {
            int barrierStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.MovePause));

            if (barrierStatus == 1 && previousBarrierPauseStatus == 0)
            {
                log.Warn("Richiesto comando PAUSA");

                // Richiesta di pausa
                PauseMotion();
                robotIsPaused = true;

                // 🔁 Aspetta che lo stato robot diventi 3 (pausa)
                const int maxAttempts = 3;
                int attempt = 0;

                do
                {
                    if (robotStatus == 3 || robotStatus == 1)
                    {
                        // robotMove_inPause = 1;
                        break;
                    }
                    await Task.Delay(100); // Attendi un po' prima di riprovare
                    attempt++;

                } while (attempt < maxAttempts);

                if (robotStatus != 3 && robotStatus != 1)
                {
                    log.Error("ERRORE: Il robot non si è messo in pausa correttamente.");
                }
                log.Warn("Comando PAUSA completato");

                previousBarrierPauseStatus = 1;
            }
            else if (barrierStatus == 0)
            {
                previousBarrierPauseStatus = 0;
            }
        }

        /// <summary>
        /// Check su uscita barriere
        /// </summary>
        private static void CheckResumeStatus()
        {
            // Get valore richiesta di pausa
            int barrierStatus = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.MovePause));

            // Get valore richiesta di resume
            int resumeMov = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_Resume));

            // Controllo se c'è stato un cambio di valore della richiesta di resume
            if (resumeMov == 1 && previousBarrierResumeStatus == 0 && barrierStatus == 0)
            {
                log.Warn("Richiesto comando RESUME");

                // Ripresa
                ResumeMotion();
                robotIsPaused = false;

                log.Warn("Comando RESUME completato");

                previousBarrierResumeStatus = 1;
            }
            else if (resumeMov == 0)
            {
                previousBarrierResumeStatus = 0;
            }
        }

        /// <summary>
        /// Check su comando di registrazione punto derivante da plc
        /// </summary>
        private static void CheckCommandRecordPoint()
        {
            // int recordPointCommand = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.SelectedPointRecordCommandIn));

            int recordPointCommand = 0;

            if (recordPointCommand > 0 && previousRecordPointRequest != recordPointCommand)
            {
                log.Warn("Richiesto comando RECORD su punto: " + recordPointCommand);

                // Registrazione punto 

                DescPose newPoint = RecPoint();
                RecordPoint?.Invoke(null, new RobotPointRecordingEventArgs(recordPointCommand, newPoint));

                //Scrivo sul PLC i nuovi valori
                switch (recordPointCommand)
                {
                    // Punto 1
                    case 1:
                        break;
                    // Punto 2
                    case 2:
                        break;
                    // Punto 3
                    case 3:
                        break;
                    // Punto 4
                    case 4:
                        break;
                    // Altrimenti
                    default:
                        log.Warn($"Tentativo di sovrascrivere il punto: {recordPointCommand}, operazione annullata.");
                        break;
                }

                log.Warn("Comando record point completato");
                previousRecordPointRequest = recordPointCommand;
            }
            else if(recordPointCommand == 0)
            {
                previousRecordPointRequest = 0;
            }
        }

        /// <summary>
        /// Check su comando di reset allarmi derivante da plc
        /// </summary>
        private static void CheckCommandResetAlarms()
        {
            int resetAlarmsCommand = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.CMD_ResetAlarms));

            if (resetAlarmsCommand > 0 && resetAlarmsCommand != previousAlarmResetRequested) // Agigungere stato precedente
            {
                log.Warn("Richiesto comando RESET allarmi");
                try
                {
                    // Reset allarme
                    //RMLib_AlarmsCleared(null, EventArgs.Empty);
                    formAlarmPage.ClearActiveAlarms();
                    // Reset valore
                    RefresherTask.AddUpdate(PLCTagName.CMD_ResetAlarms, 0, "INT16");
                    log.Warn("Comando RESET completato");
                }
                catch(Exception)
                {
                    log.Error("Eccezione generata durante reset allarmi");
                }
                previousAlarmResetRequested = resetAlarmsCommand;
            }
            else if(resetAlarmsCommand == 0)
            {
                previousAlarmResetRequested = 0;
            }
        }

        #endregion

        #region Metodi interni

        private static void AbortTasks()
        {
            taskManager.StopTask(TaskHighPriorityName);
            taskManager.StopTask(TaskLowPriorityName);
            taskManager.StopTask(TaskHomeRoutine);
        }

        private static void ReStartTasks()
        {

        }

        /// <summary>
        /// Metodo helper che tenta di ricreare e riconnettere l'oggetto robot.
        /// Non è in un loop, viene chiamato dal Guardian quando necessario.
        /// </summary>
        private static async Task AttemptReconnectToRobot()
        {
            try
            {
                log.Warn("[Reconnect] Tentativo di ricreazione dell'oggetto Robot...");

                // 1. Ricrea l'oggetto da zero!
                robot = new Robot();

                // 2. Esegui di nuovo la procedura di connessione RPC e avvio dei thread di libreria
                int rpcResult = robot.RPC(RobotIpAddress);

                if (rpcResult == 0)
                {
                    // Diamo un secondo per stabilizzare
                    await Task.Delay(1000);

                    log.Warn("[Reconnect] Oggetto Robot ricreato.");

                    //Reset stati precedenti
                    lastMode = -1;
                    stableMode = -1;

                    // La prossima iterazione del Guardian lo confermerà.
                    AlarmManager.isRobotConnected = true;
                    //RefresherTask.AddUpdate(PLCTagName.Emergency, 0, "INT16");-----------------------

                    // Faccio ripartire i manager
                    frameManager = new Frames(robot);
                    toolManager = new Tools(robot);
                    collisionManager = new Collisions(robot);

                    SetRobotProperties();

                    // Inizializzazione mode
                    ROBOT_STATE_PKG robot_state_pkg = new ROBOT_STATE_PKG();
                    //robot.GetRobotRealTimeState(ref robot_state_pkg);
                    GetRobotRealTimeState(ref robot_state_pkg);
                    currentRobotMode = robot_state_pkg.robot_mode;
                    isAutomaticMode = currentRobotMode == 0;

                    GetRobotInfo();
                }
                else
                {
                    log.Warn("[Reconnect] Chiamata RPC fallita durante la riconnessione.");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[Reconnect] Errore durante il tentativo di riconnessione: {ex.Message}");
            }
        }

        /// <summary>
        /// Esegue scrittua su plc
        /// </summary>
        private static void SendUpdatesToPLC()
        {
            RefresherTask.AddUpdate(PLCTagName.ApplicationComRobot_active, Convert.ToInt16(AlarmManager.isRobotConnected), "INT16"); // Scrittura comunicazione con robot attiva
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_Cycle_Home, stepHomeRoutine, "INT16"); // Scrittura fase ciclo home a PLC
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_MainCycle, step, "INT16"); // Scrittura fase ciclo main a PLC
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_Cycle_Pick, stepPick, "INT16"); // Scrittura fase ciclo pick a PLC
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_Cycle_Place, stepPlace, "INT16"); // Scrittura fase ciclo place a PLC
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Home, CycleRun_Home, "INT16"); // Scrittura valore avvio/stop ciclo home
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Main, CycleRun_Main, "INT16"); // Scrittura valore avvio/stop ciclo main
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Pick, CycleRun_Pick, "INT16"); // Scrittura valore avvio/stop ciclo pick
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Place, CycleRun_Place, "INT16"); // Scrittura valore avvio/stop ciclo place
            RefresherTask.AddUpdate(PLCTagName.Robot_error, robotError, "INT16"); // Scrittura stato errore del robot
            RefresherTask.AddUpdate(PLCTagName.Robot_enable, robotEnableStatus, "INT16"); // Scrittura stato enable del robot
            RefresherTask.AddUpdate(PLCTagName.Robot_status, robotStatus, "INT16"); // Scrittura stato del robot
            RefresherTask.AddUpdate(PLCTagName.ACT_N_Tool, currentTool, "INT16"); // Scrittura stato del robot
            RefresherTask.AddUpdate(PLCTagName.ACT_N_Frame, currentUser, "INT16"); // Scrittura stato del robot
            RefresherTask.AddUpdate(PLCTagName.ACT_CollisionLevel, currentCollisionLevel, "INT16"); // Scrittura stato del robot

            // RefresherTask.AddUpdate(PLCTagName.Move_InPause, robotMove_inPause, "INT16"); // Scrittura feedback pausa del robot
        }

        /// <summary>
        /// Invoca metodo relativo al cambio di velocità del robot
        /// </summary>
        /// <param name="vel">Velocità impostata al Robot</param>
        public static void TriggerRobotVelocityChangedEvent(int vel)
        {
            RobotVelocityChanged?.Invoke(vel, EventArgs.Empty);
        }

        /// <summary>
        /// Invoca metodo relativo al cambio di modalità del robot
        /// </summary>
        /// <param name="mode"></param>
        public static void TriggerRobotModeChangedEvent(int mode)
        {
            RobotModeChanged?.Invoke(mode, EventArgs.Empty);
        }

        /// <summary>
        /// Registra e restituisce punto posizione attuale del Robot
        /// </summary>
        /// <returns></returns>
        public static DescPose RecPoint()
        {
            DescPose pos = new DescPose();

            // Salvo le posizioni registrate
            robot.GetActualTCPPose(flag, ref pos);

            RoundPositionDecimals(ref pos, 3);

            return pos;
        }

        /// <summary>
        /// Imposta la velocità predefinita per eseguire la home routine
        /// </summary>
        public static void SetHomeRoutineSpeed()
        {
            //robot.SetSpeed(homeRoutineSpeed);
            SetRobotSpeed(homeRoutineSpeed);
            vel = homeRoutineVel;
            acc = homeRoutineAcc;
        }

        /// <summary>
        /// Resetta la velocità utilizzata per la home routine
        /// </summary>
        public static void ResetHomeRoutineSpeed()
        {
            //robot.SetSpeed(robotProperties.Speed);
            SetRobotSpeed(robotProperties.Speed);
            vel = robotProperties.Velocity;
            acc = robotProperties.Acceleration;
        }

        /// <summary>
        /// Esegue check su Robot enable
        /// </summary>
        public static async Task CheckIsRobotEnable()
        {
            // Controllo se il robot è abilitato tramite PLC
            isEnabledNow = Convert.ToBoolean(PLCConfig.appVariables.getValue(PLCTagName.Enable));

            if (isEnabledNow && !prevIsEnable)
            {
                // Abilitazione del robot
                log.Warn("[ENABLE] Richiesta abilitazione robot");
                robot.RobotEnable(1);
                prevIsEnable = true;
                prevIsNotEnable = false; // Resetta lo stato "non abilitato"
                AlarmManager.blockingAlarm = false;
                robotEnableStatus = 1;
                currentIndex = -1;
                log.Warn("[ENABLE] Abilitazione robot completata");
            }
            else if (!isEnabledNow && !prevIsNotEnable)
            {
                // Disabilitazione del robot
                log.Warn("[ENABLE] Richiesta disabilitazione robot");
                robot.StopMotion(); // Cancellazione della coda di punti
                AlarmManager.blockingAlarm = true;
                JogMovement.StopJogRobotTask(); // Ferma il thread di Jog
                await Task.Delay(10);
                robot.RobotEnable(0);
                prevIsNotEnable = true;
                prevIsEnable = false; // Resetta lo stato "abilitato"
                prevIsManual = false;
                pauseCycleRequested = false;
                currentIndex = -1;
                robotEnableStatus = 0;
                UC_FullDragModePage.debugCurrentIndex = -1;
                log.Warn("[ENABLE] Disabilitazione robot completata");
            }
        }

        /// <summary>
        /// Metodo che ferma il robot e cancella la coda di punti
        /// </summary>
        public static void ClearRobotQueue()
        {
            AlarmManager.isRobotMoving = false;
            robot.PauseMotion();
            robot.StopMotion();
        }

        /// <summary>
        /// Creazione di un allarme quando il robot si ferma
        /// </summary>
        /// <param name="id">ID allarme</param>
        /// <param name="description">Descrizione allarme</param>
        /// <param name="timestamp">Timestamp allarme</param>
        /// <param name="device">Device da cui deriva l'allarme</param>
        /// <param name="state">ON-OFF</param>
        public static void CreateRobotAlarm(string id, string description, string timestamp, string device, string state)
        {
            // Solleva l'evento quando il robot si ferma
            OnRobotAlarm(new RobotAlarmsEventArgs(id, description, timestamp, device, state));
        }

        /// <summary>
        /// Metodo che aggiunge alla lista degli allarmi l'allarme
        /// </summary>
        /// <param name="e"></param>
        public static void OnRobotAlarm(RobotAlarmsEventArgs e)
        {
            // Calcola il timestamp Unix in millisecondi
            long unixTimestamp = ((DateTimeOffset)Convert.ToDateTime(e.Timestamp)).ToUnixTimeMilliseconds();

            RobotDAO.SaveRobotAlarm(ConnectionString, Convert.ToInt32(e.Id), e.Description,
                unixTimestamp.ToString(), e.Device, e.State);
            formAlarmPage.AddAlarmToList(e.Id, e.Description, e.Timestamp, e.Device, e.State);
            TriggerAllarmeGenerato();

        }

        /// <summary>
        /// Check su movimento del Robot
        /// </summary>
        /// <param name="updates"></param>
        public static void CheckIsRobotMoving(List<(string key, bool value, string type)> updates)
        {

            if (AlarmManager.isRobotConnected)
            {
                double[] coordNewTCPposition = {
                    Math.Round(TCPCurrentPosition.tran.x, 0),
                    Math.Round(TCPCurrentPosition.tran.y, 0),
                    Math.Round(TCPCurrentPosition.tran.z, 0),
                    Math.Round(TCPCurrentPosition.rpy.rx, 0),
                    Math.Round(TCPCurrentPosition.rpy.ry, 0),
                    Math.Round(TCPCurrentPosition.rpy.rz, 0)
                };

                double[] coordpreviousTCPposition = {
                    Math.Round(previousTCPposition.tran.x, 0),
                    Math.Round(previousTCPposition.tran.y, 0),
                    Math.Round(previousTCPposition.tran.z, 0),
                    Math.Round(previousTCPposition.rpy.rx, 0),
                    Math.Round(previousTCPposition.rpy.ry, 0),
                    Math.Round(previousTCPposition.rpy.rz, 0)
                };

                //TODO: è possibile aggiungere una tolleranza per ridurre ancora la quantità di allarmi generati

                // Confronta gli array arrotondati
                bool sonoUguali = coordNewTCPposition.SequenceEqual(coordpreviousTCPposition);

                if (sonoUguali)
                {
                    if (AlarmManager.isRobotMoving)
                    {
                        AlarmManager.isRobotMoving = false;
                        RobotIsMoving?.Invoke(false, EventArgs.Empty);
                        robotMovingStartTime = null; // Resetta il timer
                    }
                }
                else
                {
                    if (!AlarmManager.isRobotMoving)
                    {
                        // Quando il robot inizia a muoversi, avvia il timer
                        if (robotMovingStartTime == null)
                        {
                            robotMovingStartTime = DateTime.Now;
                        }
                        else if ((DateTime.Now - robotMovingStartTime.Value).TotalSeconds > 2)
                        {
                            // Invoca l'evento solo dopo 1 secondo
                            AlarmManager.isRobotMoving = true;
                            RobotIsMoving?.Invoke(true, EventArgs.Empty);
                            robotMovingStartTime = null; // Resetta il timer dopo l'invocazione
                        }
                    }
                    else
                    {
                        robotMovingStartTime = null; // Resetta il timer se torna falso
                    }
                }
            }

            // Aggiorna la posizione TCP precedente con la posizione TCP attuale
            previousTCPposition.tran.x = TCPCurrentPosition.tran.x;
            previousTCPposition.tran.y = TCPCurrentPosition.tran.y;
            previousTCPposition.tran.z = TCPCurrentPosition.tran.z;
            previousTCPposition.rpy.rx = TCPCurrentPosition.rpy.rx;
            previousTCPposition.rpy.ry = TCPCurrentPosition.rpy.ry;
            previousTCPposition.rpy.rz = TCPCurrentPosition.rpy.rz;

        }

        #endregion

        #region Metodi movimento

        /// <summary>
        /// Metodo che porta il Robot in HomePosition
        /// </summary>
        public static void GoToHomePosition()
        {
            var restPose = ApplicationConfig.applicationsManager.GetPosition("1", "RM");
            DescPose pHome = new DescPose(restPose.x, restPose.y, restPose.z, restPose.rx, restPose.ry, restPose.rz);

            blendT = 200;
            int result = robot.MoveCart(pHome, tool, user, vel, acc, ovl, blendT, config);

            GetRobotMovementCode(result);

            if (result != 0)
                throw new Exception("Err code: " + result);
        }

        /// <summary>
        /// Metodo che porta il Robot in punto safe prima di tornare in home
        /// </summary>
        public static void GoToSafePoint()
        {
            var restPose = ApplicationConfig.applicationsManager.GetPosition("1", "RM");
            DescPose offset = new DescPose(0, 0, 0, 0, 0, 0); // Nessun offset
            ExaxisPos epos = new ExaxisPos(0, 0, 0, 0); // Nessun asse esterno
            byte offsetFlag = 0; // Flag per offset (0 = disabilitato)

            if (isInPositionPlace1)
            {
                var pIntermedioPallet1 = ApplicationConfig.applicationsManager.GetPosition("pIntPallet1_low", "RM");

                DescPose descPosPassaggio = new DescPose(
                    pIntermedioPallet1.x,
                    pIntermedioPallet1.y,
                    restPose.z,
                    TCPCurrentPosition .rpy.rx,
                    TCPCurrentPosition.rpy.ry,
                    TCPCurrentPosition.rpy.rz
                    );

                JointPos jointPosPassaggio = new JointPos(0, 0, 0, 0, 0, 0);
                robot.GetInverseKin(0, descPosPassaggio, -1, ref jointPosPassaggio);

                blendR = 10;
                int movementResult = robot.MoveL(jointPosPassaggio, descPosPassaggio, 
                    tool, user, 100, 100, ovl, blendR, epos, 0, offsetFlag, offset);
                GetRobotMovementCode(movementResult);

                endingPoint = descPosPassaggio;

            }
            else
            if (isInPositionPlace2)
            {

                var pIntermedioPallet2 = ApplicationConfig.applicationsManager.GetPosition("pIntPallet2_low", "RM");

                DescPose descPosPassaggio = new DescPose(
                    pIntermedioPallet2.x,
                    pIntermedioPallet2.y,
                    restPose.z,
                    TCPCurrentPosition.rpy.rx,
                    TCPCurrentPosition.rpy.ry,
                    TCPCurrentPosition.rpy.rz
                    );

                JointPos jointPosPassaggio = new JointPos(0, 0, 0, 0, 0, 0);
                robot.GetInverseKin(0, descPosPassaggio, -1, ref jointPosPassaggio);

                blendR = 10;
                int movementResult = robot.MoveL(jointPosPassaggio, descPosPassaggio,
                    tool, user, 100, 100, ovl, blendR, epos, 0, offsetFlag, offset);
                GetRobotMovementCode(movementResult);

                endingPoint = descPosPassaggio;
            }
            else
            {
                log.Info("Robot in posizione safe per tornare in home");
            }
        }

        /// <summary>
        /// Sposta il robot alla posizione definita
        /// </summary>
        /// <param name="target"></param>
        /// <exception cref="Exception"></exception>
        private static void GoToApproachHomePosition(DescPose target)
        {
            #region Parametri movimento

            DescPose offset = new DescPose(0, 0, 0, 0, 0, 0); // Nessun offset
            ExaxisPos epos = new ExaxisPos(0, 0, 0, 0); // Nessun asse esterno
            byte offsetFlag = 0; // Flag per offset (0 = disabilitato)

            #endregion

            JointPos jPosTarget = new JointPos(0, 0, 0, 0, 0, 0);
            robot.GetInverseKin(0, target, -1, ref jPosTarget);

            //blendT = 100;
            //int result = robot.MoveCart(target, tool, user, vel, acc, ovl, blendT, config);
            blendR = 10;
            int movementResult = robot.MoveL(jPosTarget, target, tool, user, vel, acc, ovl, blendR, epos, 0, offsetFlag, offset);


            GetRobotMovementCode(movementResult);

            if (movementResult != 0)
                throw new Exception("Err code: " + movementResult);
        }

        #endregion

        #region Metodi helper

        /// <summary>
        /// Legge lo stato di una singola Uscita Digitale (DO) del controllore.
        /// </summary>
        /// <param name="doIndex">L'indice dell'uscita da leggere (da 0 a 15).</param>
        /// <param name="isOn">True se l'uscita è ON, False se è OFF.</param>
        /// <param name="do_state_h"></param>
        /// <param name="do_state_l"></param>
        /// <returns>True se la lettura ha avuto successo, False in caso di errore.</returns>
        public static bool TryGetSingleDOState(int doIndex, out bool isOn, int do_state_h, int do_state_l)
        {
            isOn = false;
            if (doIndex < 0 || doIndex > 15)
            {
                log.Error($"Indice DO non valido: {doIndex}. Deve essere tra 0 e 15.");
                return false;
            }

            if (doIndex <= 7)
            {
                // L'uscita è nel registro "basso" (do_state_l)
                // Usiamo l'operatore AND bitwise per isolare il bit che ci interessa.
                // (1 << doIndex) crea una maschera con un solo '1' nella posizione giusta.
                // Esempio per DO2: la maschera è 00000100 in binario.
                isOn = (do_state_l & (1 << doIndex)) != 0;
            }
            else
            {
                // L'uscita è nel registro "alto" (do_state_h)
                int bitIndexInHighRegister = doIndex - 8; // DO8 è il bit 0, DO9 è il bit 1, etc.
                isOn = (do_state_h & (1 << bitIndexInHighRegister)) != 0;
            }

            return true;
        }
    
        /// <summary>
        /// Calcola la  pose in cui mettere la scatola nel pallet. <br/>
        /// Il calcolo si basa sulla divisione del pallet (messo per il lato lungo in basso) in una matrice di place in questa maniera: <br/>
        /// /  (Larghezza) = Divisione in colonne <br/>
        /// -- (Lunghezza) = Divisione in righe <br/>
        /// I  (Altezza)   = Divisione in strati <br/>
        /// Inoltre sono necessiarie le misure Larg,Lung,Alt della scatola <br/>
        /// NB: le scatole devono essere necessariamente tutte grandi uguali nello stesso pallet <br/>
        /// </summary>
        /// <param name="riga">Riga che identifica il posto in cui mettere la nuova scatola</param>
        /// <param name="colonna">Colonna che identifica il posto in cui mettere la nuova scatola</param>
        /// <param name="strato">Strato in cui mettere la nuova scatola</param>
        /// <param name="larghezzaScatola">Larghezza della scatola(mm)</param>
        /// <param name="profonditaScatola">Lunghezza della scatola(mm)</param>
        /// <param name="altezzaScatola">Altezza della scatola(mm)</param>
        /// <param name="originePallet">Punto di origine del pallet, cioè il punto dell'angolo in alto a sinistra. Posizionare il TCP proprio sopra di esso.</param>
        /// <returns></returns>
        private static DescPose CalcolaPosizioneScatola(
            int riga,
            int colonna,
            int strato,
            double larghezzaScatola,
            double profonditaScatola,
            double altezzaScatola,
            DescPose originePallet
            )
        {
            double x = originePallet.tran.x + (colonna * larghezzaScatola) + (larghezzaScatola / 2.0);
            double y = originePallet.tran.y + (riga * profonditaScatola) + (profonditaScatola / 2.0);
            double z = originePallet.tran.z + (strato * altezzaScatola);

            double rx = originePallet.rpy.rx;
            double ry = originePallet.rpy.ry;
            double rz = originePallet.rpy.rz;

            return new DescPose(x, y, z, rx, ry, rz);
        }

        /// <summary>
        /// Gnerazione di un allarme
        /// </summary>
        /// <param name="maincode"></param>
        /// <param name="subcode"></param>
        public static void GenerateAlarm(int maincode, int subcode)
        {
            DataRow robotAlarm;
            DateTime now;
            long unixTimestamp;
            DateTime dateTime;
            string formattedDate;
            string id, description, timestamp, device, state;

            if (!IsAlarmAlreadySignaled(maincode.ToString() + subcode.ToString()))
            {
                robotAlarm = RobotDAO.GetRobotAlarm(ConnectionString, maincode, subcode);
                if (robotAlarm != null)
                {
                    // Ottieni la data e l'ora attuali
                    now = DateTime.Now;

                    // Calcola il timestamp Unix in millisecondi
                    unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();

                    dateTime = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixTimestamp.ToString())).DateTime.ToLocalTime();
                    formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                    if (robotAlarm["id"].ToString() == "")
                    {
                        id = "9999";
                        description = "Generic/Not found";
                        timestamp = formattedDate;
                        device = "Robot";
                        state = "ON";
                    }
                    else
                    {
                        id = robotAlarm["id"].ToString();
                        description = robotAlarm["descr_MainCode"].ToString() + ": " + robotAlarm["descr_SubCode"].ToString();
                        timestamp = formattedDate;
                        device = "Robot";
                        state = "ON";
                    }
                    CreateRobotAlarm(id, description, timestamp, device, state);
                    MarkAlarmAsSignaled(maincode.ToString() + subcode.ToString());
                    log.Warn(robotAlarm["descr_MainCode"].ToString() + ": " + robotAlarm["descr_SubCode"].ToString());
                }
                else
                {
                    // Ottieni la data e l'ora attuali
                    now = DateTime.Now;

                    // Calcola il timestamp Unix in millisecondi
                    unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();

                    dateTime = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixTimestamp.ToString())).DateTime.ToLocalTime();
                    formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                    id = "9999";
                    description = "Generic/Not found";
                    timestamp = formattedDate;
                    device = "Robot";
                    state = "ON";

                    CreateRobotAlarm(id, description, timestamp, device, state);
                }

                // Segnalo che è presente un allarme bloccante (allarme robot)
                AlarmManager.blockingAlarm = true;
                robotError = 1;
            }
        }

        /// <summary>
        /// Ottiene le informazioni del robot attraverso i metodi bloccanti della libreria
        /// </summary>
        private static void GetRobotInfo()
        {
            if (AlarmManager.isRobotConnected)
            {
                log.Info("Recupero informazioni del robot");
                robot.GetSDKVersion(ref RobotSdkVer);
                robot.GetControllerIP(ref RobotCurrentIP);
                robot.GetSoftwareVersion(ref RobotModelVer, ref RobotWebVer, ref RobotControllerVer);
                robot.GetFirmwareVersion(ref RobotFwBoxBoardVer, ref RobotFwDriver1Ver, ref RobotFwDriver2Ver, ref RobotFwDriver3Ver,
                    ref RobotFwDriver4Ver, ref RobotFwDriver5Ver, ref RobotFwDriver6Ver, ref RobotFwEndBoardVer);
                robot.GetHardwareVersion(ref RobotHwBoxBoardVer, ref RobotHwDriver1Ver, ref RobotHwDriver2Ver, ref RobotHwDriver3Ver,
                    ref RobotHwDriver4Ver, ref RobotHwDriver5Ver, ref RobotHwDriver6Ver, ref RobotHwEndBoardVer);
            }
        }

        /// <summary>
        /// Check su errori comunicati da PLC
        /// </summary>
        /// <param name="alarmValues"></param>
        /// <param name="alarmDescriptions"></param>
        /// <param name="now"></param>
        /// <param name="unixTimestamp"></param>
        /// <param name="dateTime"></param>
        /// <param name="formattedDate"></param>
        private static void GetPLCErrorCode(
            Dictionary<string, object> alarmValues,
            Dictionary<string, string> alarmDescriptions,
            DateTime now,
            long unixTimestamp,
            DateTime dateTime,
            string formattedDate
            )
        {
            /*
            object alarmsPresent;

            lock (PLCConfig.appVariables)
            {
                alarmsPresent = PLCConfig.appVariables.getValue("PLC1_" + "Alarm present");

                if (Convert.ToBoolean(alarmsPresent))
                {
                    foreach (var key in alarmDescriptions.Keys)
                    {
                        alarmValues[key] = PLCConfig.appVariables.getValue("PLC1_" + key);
                    }
                }
            }
            */
            /*
            try
            {

                foreach (var key in alarmDescriptions.Keys)
                {
                    alarmValues[key] = PLCConfig.appVariables.getValue("PLC1_" + key);
                }

                // if (Convert.ToBoolean(alarmsPresent))
                // {
                now = DateTime.Now;
                unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();
                dateTime = DateTimeOffset.FromUnixTimeMilliseconds(unixTimestamp).DateTime.ToLocalTime();
                formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                foreach (var alarm in alarmValues)
                {
                    if (Convert.ToBoolean(alarm.Value) && !IsAlarmAlreadySignaled(alarm.Key))
                    {
                        string id = GenerateAlarmId(alarm.Key);
                        CreateRobotAlarm(id, alarmDescriptions[alarm.Key], formattedDate, "PLC", "ON");
                        MarkAlarmAsSignaled(alarm.Key);
                    }
                }
                // }
            }
            catch(Exception ex)
            {

            }
            */
        }

        /// <summary>
        /// Avvisa se un allarme è già stato segnalato
        /// </summary>
        /// <param name="alarmKey"></param>
        /// <returns></returns>
        private static bool IsAlarmAlreadySignaled(string alarmKey)
        {
            return allarmiSegnalati.ContainsKey(alarmKey) && allarmiSegnalati[alarmKey];
        }

        /// <summary>
        /// Imposta l'allarme come segnalato
        /// </summary>
        /// <param name="alarmKey"></param>
        private static void MarkAlarmAsSignaled(string alarmKey)
        {
            if (allarmiSegnalati.ContainsKey(alarmKey))
            {
                allarmiSegnalati[alarmKey] = true;
            }
            else
            {
                allarmiSegnalati.Add(alarmKey, true);
            }
        }

        /// <summary>
        /// Legge allarmi derivanti dal Robot
        /// </summary>
        private static void GetRobotErrorCode()
        {
            DataRow robotAlarm;
            DateTime now;
            string id;
            string description;
            string timestamp;
            string device;
            string state;
            long unixTimestamp;
            DateTime dateTime;
            string formattedDate;

            if (AlarmManager.isRobotConnected)
            {
                err = robot.GetRobotErrorCode(ref maincode, ref subcode);
                if (maincode != 0 && !IsAlarmAlreadySignaled(maincode.ToString() + subcode.ToString()))
                {
                    robotAlarm = RobotDAO.GetRobotAlarm(ConnectionString, maincode, subcode);
                    if (robotAlarm != null)
                    {
                        Console.WriteLine($"mainErrCode {maincode} subErrCode {subcode} ");

                        // Ottieni la data e l'ora attuali
                        now = DateTime.Now;

                        // Calcola il timestamp Unix in millisecondi
                        unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();

                        dateTime = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixTimestamp.ToString())).DateTime.ToLocalTime();
                        formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                        if (robotAlarm["id"].ToString() == "")
                        {
                            id = "9999";
                            description = "Generic/Not found";
                            timestamp = formattedDate;
                            device = "Robot";
                            state = "ON";
                        }
                        else
                        {
                            id = robotAlarm["id"].ToString();
                            description = robotAlarm["descr_MainCode"].ToString() + ": " + robotAlarm["descr_SubCode"].ToString();
                            timestamp = formattedDate;
                            device = "Robot";
                            state = "ON";
                        }
                        CreateRobotAlarm(id, description, timestamp, device, state);
                        MarkAlarmAsSignaled(maincode.ToString() + subcode.ToString());
                        log.Warn(robotAlarm["descr_MainCode"].ToString() + ": " + robotAlarm["descr_SubCode"].ToString());
                    }
                    else
                    {
                        // Ottieni la data e l'ora attuali
                        now = DateTime.Now;

                        // Calcola il timestamp Unix in millisecondi
                        unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();

                        dateTime = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixTimestamp.ToString())).DateTime.ToLocalTime();
                        formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                        id = "9999";
                        description = "Generic/Not found";
                        timestamp = formattedDate;
                        device = "Robot";
                        state = "ON";

                        CreateRobotAlarm(id, description, timestamp, device, state);
                        MarkAlarmAsSignaled(maincode.ToString() + subcode.ToString());
                        log.Warn($"Allarme generato: Generic/Not found MainCode: {maincode}, SubCode: {subcode}");
                    }

                    // Segnalo che è presente un allarme bloccante (allarme robot)
                    AlarmManager.blockingAlarm = true;
                    robotError = 1;
                }
                else if (maincode == 0)
                {
                    robotError = 0;
                }
            }
        }

        /// <summary>
        /// Reset iniziali delle variabili PLC
        /// </summary>
        private static void ResetPLCVariables()
        {/*
            var HomePoint = ApplicationConfig.applicationsManager.GetPosition("1", "RM"); // Get punto di home point
            RefresherTask.AddUpdate(PLCTagName.HomePoint_X, HomePoint.x, "FLOAT"); // Scrittura xCoord punto di home point
            RefresherTask.AddUpdate(PLCTagName.HomePoint_Y, HomePoint.y, "FLOAT"); // Scrittura yCoord punto di home point
            RefresherTask.AddUpdate(PLCTagName.HomePoint_Z, HomePoint.z, "FLOAT"); // Scrittura zCoord punto di home point
            // RefresherTask.AddUpdate(PLCTagName.HomePoint_RX, HomePoint.rx, "FLOAT"); // Scrittura rxCoord punto di home point
            // RefresherTask.AddUpdate(PLCTagName.HomePoint_RY, HomePoint.ry, "FLOAT"); // Scrittura ryCoord punto di home point
            // RefresherTask.AddUpdate(PLCTagName.HomePoint_RZ, HomePoint.rz, "FLOAT"); // Scrittura rzCoord punto di home point

            var pickPoint_Box1 = ApplicationConfig.applicationsManager.GetPosition("101", "RM"); // Get punto di pick box 1
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box1_X, pickPoint_Box1.x, "FLOAT"); // Scrittura xCoord punto di pick box 1
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box1_Y, pickPoint_Box1.y, "FLOAT"); // Scrittura yCoord punto di pick box 1
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box1_Z, pickPoint_Box1.z, "FLOAT"); // Scrittura zCoord punto di pick box 1
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box1_RX, pickPoint_Box1.rx, "FLOAT"); // Scrittura rxCoord punto di pick box 1
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box1_RY, pickPoint_Box1.ry, "FLOAT"); // Scrittura ryCoord punto di pick box 1
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box1_RZ, pickPoint_Box1.rz, "FLOAT"); // Scrittura rzCoord punto di pick box 1

            var pickPoint_Box2 = ApplicationConfig.applicationsManager.GetPosition("201", "RM"); // Get punto di pick box 2
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box2_X, pickPoint_Box2.x, "FLOAT"); // Scrittura xCoord punto di pick box 2
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box2_Y, pickPoint_Box2.y, "FLOAT"); // Scrittura yCoord punto di pick box 2
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box2_Z, pickPoint_Box2.z, "FLOAT"); // Scrittura zCoord punto di pick box 2
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box2_RX, pickPoint_Box2.rx, "FLOAT"); // Scrittura rxCoord punto di pick box 2
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box2_RY, pickPoint_Box2.ry, "FLOAT"); // Scrittura ryCoord punto di pick box 2
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box2_RZ, pickPoint_Box2.rz, "FLOAT"); // Scrittura rzCoord punto di pick box 2

            var pickPoint_Box3 = ApplicationConfig.applicationsManager.GetPosition("301", "RM"); // Get punto di pick box 3
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box3_X, pickPoint_Box3.x, "FLOAT"); // Scrittura xCoord punto di pick box 3
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box3_Y, pickPoint_Box3.y, "FLOAT"); // Scrittura yCoord punto di pick box 3
            RefresherTask.AddUpdate(PLCTagName.PickPoint_Box3_Z, pickPoint_Box3.z, "FLOAT"); // Scrittura zCoord punto di pick box 3
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box3_RX, pickPoint_Box3.rx, "FLOAT"); // Scrittura rxCoord punto di pick box 3
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box3_RY, pickPoint_Box3.ry, "FLOAT"); // Scrittura ryCoord punto di pick box 3
            // RefresherTask.AddUpdate(PLCTagName.PickPoint_Box3_RZ, pickPoint_Box3.rz, "FLOAT"); // Scrittura rzCoord punto di pick box 3

            var PlacePoint_Pallet1_Box1 = ApplicationConfig.applicationsManager.GetPosition("1101", "RM"); // Get punto di place pallet 1 box 1
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box1_X, PlacePoint_Pallet1_Box1.x, "FLOAT"); // Scrittura xCoord punto di place pallet 1 box 1
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box1_Y, PlacePoint_Pallet1_Box1.y, "FLOAT"); // Scrittura yCoord punto di place pallet 1 box 1
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box1_Z, PlacePoint_Pallet1_Box1.z, "FLOAT"); // Scrittura zCoord punto di place pallet 1 box 1
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box1_RX, PlacePoint_Pallet1_Box1.rx, "FLOAT"); // Scrittura rxCoord punto di place pallet 1 box 1
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box1_RY, PlacePoint_Pallet1_Box1.ry, "FLOAT"); // Scrittura ryCoord punto di place pallet 1 box 1
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box1_RZ, PlacePoint_Pallet1_Box1.rz, "FLOAT"); // Scrittura rzCoord punto di place pallet 1 box 1

            var PlacePoint_Pallet1_Box2 = ApplicationConfig.applicationsManager.GetPosition("1201", "RM"); // Get punto di place pallet 1 box 2
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box2_X, PlacePoint_Pallet1_Box2.x, "FLOAT"); // Scrittura xCoord punto di place pallet 1 box 2
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box2_Y, PlacePoint_Pallet1_Box2.y, "FLOAT"); // Scrittura yCoord punto di place pallet 1 box 2
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box2_Z, PlacePoint_Pallet1_Box2.z, "FLOAT"); // Scrittura zCoord punto di place pallet 1 box 2
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box2_RX, PlacePoint_Pallet1_Box2.rx, "FLOAT"); // Scrittura rxCoord punto di place pallet 1 box 2
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box2_RY, PlacePoint_Pallet1_Box2.ry, "FLOAT"); // Scrittura ryCoord punto di place pallet 1 box 2
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box2_RZ, PlacePoint_Pallet1_Box2.rz, "FLOAT"); // Scrittura rzCoord punto di place pallet 1 box 2

            var PlacePoint_Pallet1_Box3 = ApplicationConfig.applicationsManager.GetPosition("1301", "RM"); // Get punto di place pallet 1 box 3
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box3_X, PlacePoint_Pallet1_Box3.x, "FLOAT"); // Scrittura xCoord punto di place pallet 1 box 3
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box3_Y, PlacePoint_Pallet1_Box3.y, "FLOAT"); // Scrittura yCoord punto di place pallet 1 box 3
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box3_Z, PlacePoint_Pallet1_Box3.z, "FLOAT"); // Scrittura zCoord punto di place pallet 1 box 3
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box3_RX, PlacePoint_Pallet1_Box3.rx, "FLOAT"); // Scrittura rxCoord punto di place pallet 1 box 3
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box3_RY, PlacePoint_Pallet1_Box3.ry, "FLOAT"); // Scrittura ryCoord punto di place pallet 1 box 3
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet1_Box3_RZ, PlacePoint_Pallet1_Box3.rz, "FLOAT"); // Scrittura rzCoord punto di place pallet 1 box 3

            var PlacePoint_Pallet2_Box1 = ApplicationConfig.applicationsManager.GetPosition("2101", "RM"); // Get punto di place pallet 2 box 1
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box1_X, PlacePoint_Pallet2_Box1.x, "FLOAT"); // Scrittura xCoord punto di place pallet 2 box 1
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box1_Y, PlacePoint_Pallet2_Box1.y, "FLOAT"); // Scrittura yCoord punto di place pallet 2 box 1
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box1_Z, PlacePoint_Pallet2_Box1.z, "FLOAT"); // Scrittura zCoord punto di place pallet 2 box 1
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box1_RX, PlacePoint_Pallet2_Box1.rx, "FLOAT"); // Scrittura rxCoord punto di place pallet 2 box 1
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box1_RY, PlacePoint_Pallet2_Box1.ry, "FLOAT"); // Scrittura ryCoord punto di place pallet 2 box 1
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box1_RZ, PlacePoint_Pallet2_Box1.rz, "FLOAT"); // Scrittura rzCoord punto di place pallet 2 box 1

            var PlacePoint_Pallet2_Box2 = ApplicationConfig.applicationsManager.GetPosition("2201", "RM"); // Get punto di place pallet 2 box 2
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box2_X, PlacePoint_Pallet2_Box2.x, "FLOAT"); // Scrittura xCoord punto di place pallet 2 box 2
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box2_Y, PlacePoint_Pallet2_Box2.y, "FLOAT"); // Scrittura yCoord punto di place pallet 2 box 2
            RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box2_Z, PlacePoint_Pallet2_Box2.z, "FLOAT"); // Scrittura zCoord punto di place pallet 2 box 2
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box2_RX, PlacePoint_Pallet2_Box2.rx, "FLOAT"); // Scrittura rxCoord punto di place pallet 2 box 2
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box2_RY, PlacePoint_Pallet2_Box2.ry, "FLOAT"); // Scrittura ryCoord punto di place pallet 2 box 2
            // RefresherTask.AddUpdate(PLCTagName.PlacePoint_Pallet2_Box2_RZ, PlacePoint_Pallet2_Box2.rz, "FLOAT"); // Scrittura rzCoord punto di place pallet 2 box 2
            */
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_MainCycle, 0, "INT16"); // Reset fase ciclo a PLC
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_Cycle_Home, 0, "INT16"); // Reset fase ciclo a PLC
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_Cycle_Pick, 0, "INT16"); // Reset fase ciclo a PLC
            RefresherTask.AddUpdate(PLCTagName.ACT_Step_Cycle_Place, 0, "INT16"); // Reset fase ciclo a PLC
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Main, 0, "INT16"); // Reset valore di avvio ciclo main 
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Home, 0, "INT16"); // Reset valore di avvio ciclo home 
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Pick, 0, "INT16"); // Reset valore di avvio ciclo pick 
            RefresherTask.AddUpdate(PLCTagName.CycleRun_Place, 0, "INT16"); // Reset valore di avvio ciclo place 
        }

        /// <summary>
        /// Verifica se il Robot si trova in posizione di Home
        /// </summary>
        private static void CheckIsRobotInHomePosition(DescPose homePose)
        {
            // Calcola lo stato corrente
            isInHomePosition = checker_pos.IsInPosition(homePose, TCPCurrentPosition);

            // Controlla se lo stato è cambiato rispetto al precedente
            if (previousIsInHomePosition == null || isInHomePosition != previousIsInHomePosition)
            {
                //if (stableMode == 2)
                {
                    if (isInHomePosition)
                    {
                        // Aggiorna l'icona della goto home pos in home page
                        RobotInHomePosition?.Invoke(null, EventArgs.Empty);
                    }
                    else
                    {
                        // Aggiorna l'icona della goto home pos in home page
                        RobotNotInHomePosition?.Invoke(null, EventArgs.Empty);
                    }
                }

                // Aggiorna solo se c'è stato un cambiamento
                RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Home_inPos, isInHomePosition ? 1 : 0, "INT16");

                // Aggiorna lo stato precedente
                previousIsInHomePosition = isInHomePosition;
            }
        }

        /// <summary>
        /// Esegue check su modalità Robot
        /// </summary>
        private static void CheckRobotMode()
        {
            // Ottieni la modalità operativa dal PLC
            mode = Convert.ToInt16(PLCConfig.appVariables.getValue(PLCTagName.Operating_Mode));

            // Controlla se la modalità è cambiata rispetto all'ultima lettura
            if (mode != lastMode)
            {
                // Aggiorna l'ultima modalità letta e il timestamp
                lastMode = mode;
                lastModeChangeTime = DateTime.Now;
                return; // Aspettiamo che il valore si stabilizzi
            }
            /*
            // Verifica se la modalità è rimasta invariata per almeno 1 secondo
            if (DateTime.Now - lastModeChangeTime < TimeSpan.FromSeconds(1) && mode != stableMode)
            {
                // Modalità confermata stabile: aggiorniamo lo stato
                stableMode = mode;

                // Cambia la modalità del robot in base alla modalità stabile
                if (stableMode == 1 && !prevIsAuto) // Passaggio alla modalità automatica
                { 
                    log.Warn("[Mode] Cambio modalità in AUTO");
                    isAutomaticMode = true;
                    SetRobotMode(0); // Imposta il robot in modalità automatica
                    JogMovement.StopJogRobotTask(); // Ferma il thread di movimento manuale
                    prevIsAuto = true;
                    prevIsManual = false;
                    prevIsOff = false;
                    TriggerRobotModeChangedEvent(1);  // Evento: modalità automatica
                }
                else if (stableMode == 2 && !prevIsManual) // Passaggio alla modalità manuale
                {
                    log.Warn("[Mode] Cambio modalità in MANUAL");
                    isAutomaticMode = false;
                    SetRobotMode(1); // Imposta il robot in modalità manuale
                    prevIsManual = true;
                    prevIsAuto = false;
                    prevIsOff = false;
                    TriggerRobotModeChangedEvent(0);  // Evento: modalità manuale
                }
                else if (stableMode == 0 && !prevIsOff) // Passaggio alla modalità Off
                {
                    log.Warn("[Mode] Cambio modalità in OFF");
                    prevIsOff = true;
                    prevIsAuto = false;
                    prevIsManual = false;
                    TriggerRobotModeChangedEvent(3);  // Evento: modalità Off
                }
            }

            // Esegui logiche aggiuntive come il movimento manuale (Jog)
            if (isEnabledNow && stableMode == 2)
            {
                JogMovement.StartJogRobotTask(); // Avvia il thread di movimento manuale (Jog)
            }*/
            if (DateTime.Now - lastModeChangeTime < TimeSpan.FromSeconds(1))
            {
                return; // Aspetta che il valore del PLC sia stabile
            }
            // CASO A: Il PLC vuole la modalità AUTOMATICA
            if (mode == 1) // 1 = AUTO secondo la tua logica PLC
            {
                // Se il robot NON è GIA' in automatico...
                if (currentRobotMode != 0) // 0 = AUTOMATICO secondo la libreria robot
                {
                    log.Warn("[Mode] Cambio modalità in AUTO");
                    isAutomaticMode = true;
                    SetRobotMode(0); // Imposta il robot in modalità automatica
                    JogMovement.StopJogRobotTask(); // Ferma il thread di movimento manuale
                    prevIsAuto = true;
                    prevIsManual = false;
                    prevIsOff = false;
                    TriggerRobotModeChangedEvent(1);  // Evento: modalità automatica
                }
            }
            // CASO B: Il PLC vuole la modalità MANUALE
            else if (mode == 2) // 2 = MANUALE secondo la tua logica PLC
            {
                // Se il robot NON è GIA' in manuale...
                if (currentRobotMode != 1) // 1 = MANUALE secondo la libreria robot
                {
                    log.Warn("[Mode] Cambio modalità in MANUAL");
                    isAutomaticMode = false;
                    SetRobotMode(1); // Imposta il robot in modalità manuale
                    prevIsManual = true;
                    prevIsAuto = false;
                    prevIsOff = false;
                    TriggerRobotModeChangedEvent(0);  // Evento: modalità manuale
                }

                // La logica per avviare il JOG va qui.
                // Se siamo in manuale (lo siamo, altrimenti saremmo entrati nell'if sopra)
                // e il robot è abilitato, avvia il task di JOG.
                if (isEnabledNow)
                {
                    JogMovement.StartJogRobotTask(); // Questo ha già il controllo per non partire più volte
                }
            }
            // CASO C: Il PLC vuole la modalità OFF o un valore non valido
            else
            {
                if (!prevIsOff)
                {
                    log.Warn("[Mode] Cambio modalità in OFF");
                    isAutomaticMode = false;
                    prevIsOff = true;
                    prevIsAuto = false;
                    prevIsManual = false;
                    TriggerRobotModeChangedEvent(3);  // Evento: modalità Off
                }
            }
        }
        /// <summary>
        /// Legge lo stato del robot
        /// </summary>
        private static void CheckStatusRobot()
        {
            ROBOT_STATE_PKG robot_state_pkg = new ROBOT_STATE_PKG();
            byte mov_robot_state;

            //robot.GetRobotRealTimeState(ref robot_state_pkg);
            GetRobotRealTimeState(ref robot_state_pkg);
            mov_robot_state = robot_state_pkg.robot_state;
            robotStatus = mov_robot_state;
            currentRobotMode = robot_state_pkg.robot_mode;
            currentRobotEnableStatus = robot_state_pkg.rbtEnableState;
        }

        /// <summary>
        /// Esegue reset del contatore degli step delle routine
        /// </summary>
        public static void ResetRobotSteps()
        {
            step = 0;
        }

        /// <summary>
        /// Controlla il tool e user correnti
        /// </summary>
        private static void CheckCurrentToolAndUser()
        {
            robot.GetActualTCPNum(1, ref currentTool);
            robot.GetActualWObjNum(1, ref currentUser);
        }

        /// <summary>
        /// Check su connessione PLC
        /// </summary>
        private static void CheckPLCConnection()
        {
            if (!AlarmManager.isPlcConnected) // Se il PLC è disconnesso
            {
                log.Error("[PLC COM] Rilevata disconnessione PLC");
                string id = "0";
                string description = "PLC disconnesso. Il ciclo è stato terminato.";

                DateTime now = DateTime.Now;
                long unixTimestamp = ((DateTimeOffset)now).ToUnixTimeMilliseconds();
                DateTime dateTime = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(unixTimestamp.ToString())).DateTime.ToLocalTime();
                string formattedDate = dateTime.ToString("dd-MM-yyyy HH:mm:ss");

                string device = "PLC";
                string state = "ON";

                if (!IsAlarmAlreadySignaled(id))
                {
                    CreateRobotAlarm(id, description, formattedDate, device, state);
                    MarkAlarmAsSignaled(id);
                }

                prevIsPlcConnected = false;
            }
            else
            {
                if (!prevIsPlcConnected)
                {
                    log.Warn("[PLC COM] Connessione PLC riavviata");

                    //Reset stati precedenti
                    lastMode = -1;
                    stableMode = -1;

                    robotCycleStopRequested = false;

                    ClearRobotAlarm();
                    ClearRobotQueue();
                    ResetRobotSteps();

                    prevIsPlcConnected = true;
                }
            }
        }

        /// <summary>
        /// Verifica se il punto corrente è all'interno dell'area di ingombro rispetto a uno qualsiasi dei punti di partenza
        /// </summary>
        /// <param name="startPoints">Array con i punti di partenza per Pick, Place e Home</param>
        /// <param name="updates">Lista di aggiornamenti</param>
        private static void CheckIsRobotInObstructionArea(DescPose[] startPoints, List<(string key, bool value, string type)> updates)
        {
            isInPositionHome = checker_ingombro_home.IsInCubeObstruction(startPoints[0], TCPCurrentPosition);
            isInPositionPick = checker_ingombro_pick.IsInCubeObstruction(startPoints[1], TCPCurrentPosition);
            //isInPositionPlace1 = checker_ingombro_place_pallet_1.IsInCubeObstruction(startPoints[2], TCPCurrentPosition);
            //isInPositionPlace2 = checker_ingombro_place_pallet_2.IsInCubeObstruction(startPoints[3], TCPCurrentPosition);
            isInPositionPlace1 = checker_ingombro_place_pallet_1.IsInParallelepipedObstruction(startPoints[2], TCPCurrentPosition);
            isInPositionPlace2 = checker_ingombro_place_pallet_2.IsInParallelepipedObstruction(startPoints[3], TCPCurrentPosition);

            bool plcIsInPositionHome = Convert.ToBoolean(PLCConfig.appVariables.getValue(PLCTagName.RET_Zone_Home_inPos));
            bool plcIsInPositionPick = Convert.ToBoolean(PLCConfig.appVariables.getValue(PLCTagName.RET_Zone_Pick_inPos));
            bool plcIsInPositionPlacePallet1 = Convert.ToBoolean(PLCConfig.appVariables.getValue(PLCTagName.RET_Zone_Place_1_inPos));
            bool plcIsInPositionPlacePallet2 = Convert.ToBoolean(PLCConfig.appVariables.getValue(PLCTagName.RET_Zone_Place_2_inPos));

            if (isInPositionPick)
            {
                if (/*prevRobotOutPick ||*/ !plcIsInPositionPick)
                {
                    prevRobotOutPick = false;
                    prevRobotOutPlace = true;
                    prevInHomePos = true;
                    prevFuoriIngombro = false;

                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Pick_inPos, 1, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet1, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet2, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Home_inPos, 0, "INT16");
                }
            }
            else if (isInPositionPlace1)
            {
                if (/*prevRobotOutPlace ||*/ !plcIsInPositionPlacePallet1)
                {
                    prevRobotOutPlace = false;
                    prevRobotOutPick = true;
                    prevInHomePos = true;
                    prevFuoriIngombro = false;

                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Pick_inPos, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet1, 1, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet2, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Home_inPos, 0, "INT16");
                }
            }
            else if (isInPositionPlace2)
            {
                if (/*prevRobotOutPlace ||*/ !plcIsInPositionPlacePallet2)
                {
                    prevRobotOutPlace = false;
                    prevRobotOutPick = true;
                    prevInHomePos = true;
                    prevFuoriIngombro = false;

                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Pick_inPos, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet1, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet2, 1, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Home_inPos, 0, "INT16");
                }
            }

            else if (isInPositionHome)
            {
                if (/*prevInHomePos != false ||*/ !plcIsInPositionHome)
                {
                    prevInHomePos = false;
                    prevRobotOutPick = true;
                    prevRobotOutPlace = true;
                    prevFuoriIngombro = false;

                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Pick_inPos, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet1, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet2, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Home_inPos, 1, "INT16");
                }
            }
            else
            {
                bool plcIsFuoriIngombro = !plcIsInPositionHome && !plcIsInPositionPick && !plcIsInPositionPlacePallet1 && !plcIsInPositionPlacePallet2;
                if (/*!prevFuoriIngombro ||*/ !plcIsFuoriIngombro)
                {
                    prevFuoriIngombro = true;
                    prevRobotOutPick = true;
                    prevRobotOutPlace = true;
                    prevInHomePos = true;

                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Pick_inPos, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet1, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Place_inPos_pallet2, 0, "INT16");
                    RefresherTask.AddUpdate(PLCTagName.ACT_Zone_Home_inPos, 0, "INT16");
                }
            }
        }

        /// <summary>
        /// Verifica se il punto corrente è all'interno dell'area di safe zone
        /// </summary>
        private static void CheckIsRobotInSafeZone(DescPose pSafeZone)
        {
            isInSafeZone = checker_safeZone.IsYLessThan(pSafeZone, TCPCurrentPosition);

            if (!AlarmManager.isFormReady)
                return;

            if (!isInSafeZone && prevIsInSafeZone != false) // Se il robot non è nella safe zone
            {
                prevIsInSafeZone = false;
                FormHomePage.Instance.RobotSafeZone.BackgroundImage = Resources.safeZone_yellow32;

            }
            else if (isInSafeZone && prevIsInSafeZone != true) // Se il robot è nella safe zone
            {
                prevIsInSafeZone = true;
                FormHomePage.Instance.RobotSafeZone.BackgroundImage = Resources.safeZone_green32;

            }

        }

        /// <summary>
        /// Verifica se il punto corrente corrisponde ai punti di pick e/o place
        /// </summary>
        private static void CheckIsRobotInPos()
        {
            bool isInPosition = checker_pos.IsInPosition(endingPoint, TCPCurrentPosition);

            if (isInPosition)
            {
                inPosition = true;
            }
            else
            {
                inPosition = false;
            }

        }

        /// <summary>
        /// Gestore dell'evento allarmi cancellati presente nella libreria RMLib.Alarms
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private static void RMLib_AlarmsCleared(object sender, EventArgs e)
        {
            var criteria = new List<(string device, string description)>
            {
                ("Robot", ""),
                ("", "PLC disconnesso. Il ciclo è stato terminato.")
            };

            bool isBlocking = formAlarmPage.IsBlockingAlarmPresent(criteria);

            if (isBlocking)
            {
                ClearRobotAlarm();
                //ClearRobotQueue();

                // Segnalo che non ci sono più allarmi bloccanti
                AlarmManager.blockingAlarm = false;

                // Abilito il tasto Start per avviare nuovamente la routine
                EnableButtonCycleEvent?.Invoke(1, EventArgs.Empty);

                // Abilito i tasti relativi al monitoring
                EnableDragModeButtons?.Invoke(null, EventArgs.Empty);
            }

            TriggerAllarmeResettato();

            // Reset degli allarmi segnalati
            foreach (var key in allarmiSegnalati.Keys.ToList())
            {
                allarmiSegnalati[key] = false;
            }
        }

        /// <summary>
        /// Esegue get del codice di movimento del robot
        /// </summary>
        /// <param name="result">Codice risultato del movimento del robot</param>
        private static void GetRobotMovementCode(int result)
        {
            if (result != 0) // Se il codice passato come parametro è diverso da 0, significa che il movimento ha generato un errore
            {
                // Get del codice di errore dal database
                DataRow code = RobotDAO.GetRobotMovementCode(ConnectionString, result);

                if (code != null) // Se il codice è presente nel dizionario nel database eseguo la get dei dettagli
                {
                    // Stampo messaggio di errore
                    //CustomMessageBox.Show(
                    //    MessageBoxTypeEnum.ERROR,
                    //    "Errcode: " + code["Errcode"].ToString() + "\nDescribe: " + code["Describe"].ToString() + "\nProcessing method: " + code["Processing method"].ToString()
                    //    );

                    // Scrivo messaggio nel log
                    log.Error("Errcode: " + code["Errcode"].ToString() + "\nDescribe: " + code["Describe"].ToString() + "\nProcessing method: " + code["Processing method"].ToString());
                }
                else // Se il codice non è presente nel dizionario nel database stampo un errore generico
                {
                    //CustomMessageBox.Show(
                    //   MessageBoxTypeEnum.ERROR,
                    //   "Errore generico durante il movimento del robot"
                    //   );

                    log.Error("Errore generico durante il movimento del robot");

                }
            }
        }

        /// <summary>
        /// Imposta le proprietà del robot prelevandole dal database.
        /// </summary>
        /// <returns>True se l'operazione ha successo, altrimenti False.</returns>
        public static bool GetRobotProperties()
        {
            try
            {
                log.Info("Inizio impostazione delle proprietà del robot dal database.");

                // Ottieni le proprietà del robot dal database
                DataTable dt_robotProperties = RobotDAO.GetRobotProperties(ConnectionString);
                if (dt_robotProperties == null)
                {
                    log.Error("La tabella delle proprietà del robot è nulla.");
                    return false;
                }

                // Estrai e assegna le proprietà del robot
                int speed = Convert.ToInt16(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_SPEED_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                float velocity = float.Parse(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_VELOCITY_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                float blendT = float.Parse(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_BLENDT_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                float acceleration = float.Parse(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_ACCELERATION_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                float ovl = float.Parse(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_OVL_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                int tool = Convert.ToInt16(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_TOOL_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                int user = Convert.ToInt16(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_USER_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                int weight = Convert.ToInt16(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_WEIGHT_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                int velRec = Convert.ToInt16(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_VELREC_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                int collLev = Convert.ToInt16(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_COLLISION_LEVELS_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());
                float blendR = float.Parse(dt_robotProperties.Rows[RobotDAOSqlite.ROBOT_PROPERTIES_BLENDR_ROW_INDEX]
                    [RobotDAOSqlite.ROBOT_PROPERTIES_VALUE_COLUMN_INDEX].ToString());

                // Creazione dell'oggetto robotProperties
                robotProperties = new RobotProperties(speed, velocity, blendT, acceleration, ovl, tool, user, weight, velRec);

                log.Info($"SetRobotProperties completata: " +
                         $" Speed: {speed}" +
                         $" Velocity: {velocity}" +
                         $" Blend T: {blendT}" +
                         $" Acceleration: {acceleration}" +
                         $" Ovl: {ovl}" +
                         $" Tool: {tool}" +
                         $" User: {user}" +
                         $" Weight: {weight}" +
                         $" VelRec: {velRec}" +
                         $" CollLev: {collLev}" +
                         $" Blend R: {blendR}");

                // Modifica delle variabili statiche e globali di RobotManager
                RobotManager.speed = robotProperties.Speed;
                RobotManager.vel = robotProperties.Velocity;
                RobotManager.acc = robotProperties.Acceleration;
                RobotManager.ovl = robotProperties.Ovl;
                RobotManager.blendT = robotProperties.Blend;
                RobotManager.tool = robotProperties.Tool;
                RobotManager.user = robotProperties.User;
                RobotManager.weight = robotProperties.Weight;
                RobotManager.velRec = robotProperties.VelRec;
                currentCollisionLevel = collLev;
                RobotManager.blendR = blendR;

                return true;
            }
            catch (Exception ex)
            {
                log.Error("Errore durante SetRobotProperties: " + ex.ToString());
                return false;
            }
        }

        /// <summary>
        /// Generazione evento da allarme ricevuto
        /// </summary>
        /// <param name="e"></param>
        protected static void OnAllarmeGenerato(EventArgs e)
        {
            AllarmeGenerato?.Invoke(null, e);
        }

        /// <summary>
        /// Generazione evento da allarmi resettati
        /// </summary>
        /// <param name="e"></param>
        protected static void OnAllarmeResettato(EventArgs e)
        {
            AllarmeResettato?.Invoke(null, e);
        }

        /// <summary>
        /// Generazione eventi
        /// </summary>
        public static void TriggerAllarmeGenerato()
        {
            OnAllarmeGenerato(EventArgs.Empty);
        }

        /// <summary>
        /// Trigger attivato quando vengono cancellati gli allarmi
        /// </summary>
        public static void TriggerAllarmeResettato()
        {
            OnAllarmeResettato(EventArgs.Empty);
        }

        /// <summary>
        /// Normalizza angolo robot
        /// </summary>
        /// <param name="angle"></param>
        /// <returns></returns>
        static float NormalizeAngle(float angle)
        {
            while (angle > 180f) angle -= 360f;
            while (angle <= -180f) angle += 360f;
            return angle;
        }

        /// <summary>
        /// Invia posizioni al PLC in formato cartesiano e joint
        /// </summary>
        /// <param name="jPos">Posizione in joint ottenuta dal calcolo di cinematica inversa partendo dalla posizione TCP</param>
        public static void CheckRobotPosition(JointPos jPos)
        {
            // Calcolo della posizione in joint eseguendo il calcolo di cinematica inversa
            robot.GetInverseKin(0, TCPCurrentPosition, -1, ref jPos);

            #region TCP

            // Scrittura posizione su asse x
            RefresherTask.AddUpdate(PLCTagName.x_actual_pos, TCPCurrentPosition.tran.x, "FLOAT");

            // Scrittura posizione su asse y
            RefresherTask.AddUpdate(PLCTagName.y_actual_pos, TCPCurrentPosition.tran.y, "FLOAT");

            // Scrittura posizione su asse z
            RefresherTask.AddUpdate(PLCTagName.z_actual_pos, TCPCurrentPosition.tran.z, "FLOAT");

            // Scrittura posizione su asse rx
            RefresherTask.AddUpdate(PLCTagName.rx_actual_pos, TCPCurrentPosition.rpy.rx, "FLOAT");

            // Scrittura posizione su asse ry
            RefresherTask.AddUpdate(PLCTagName.ry_actual_pos, TCPCurrentPosition.rpy.ry, "FLOAT");

            // Scrittura posizione su asse rz
            RefresherTask.AddUpdate(PLCTagName.rz_actual_pos, TCPCurrentPosition.rpy.rz, "FLOAT");

            #endregion

            #region Joint

            // Scrittura posizione giunto 1
            RefresherTask.AddUpdate(PLCTagName.j1_actual_pos, jPos.jPos[0], "FLOAT");

            // Scrittura posizione giunto 2
            RefresherTask.AddUpdate(PLCTagName.j2_actual_pos, jPos.jPos[1], "FLOAT");

            // Scrittura posizione giunto 3
            RefresherTask.AddUpdate(PLCTagName.j3_actual_pos, jPos.jPos[2], "FLOAT");

            // Scrittura posizione giunto 4
            RefresherTask.AddUpdate(PLCTagName.j4_actual_pos, jPos.jPos[3], "FLOAT");

            // Scrittura posizione giunto 5
            RefresherTask.AddUpdate(PLCTagName.j5_actual_pos, jPos.jPos[4], "FLOAT");

            // Scrittura posizione giunto 6
            RefresherTask.AddUpdate(PLCTagName.j6_actual_pos, jPos.jPos[5], "FLOAT");

            #endregion
        }

        /// <summary>
        /// Approssima i valori delle posizioni a n cifre decimali
        /// </summary>
        /// <param name="dp">Contiene il riferimento allo struct che contiene i valori da approssimare</param>
        /// <param name="digits">Numero di cifre decimali desiderate</param>
        private static void RoundPositionDecimals(ref DescPose dp, int digits)
        {
            dp.tran.x = Math.Round(dp.tran.x, digits);
            dp.tran.y = Math.Round(dp.tran.y, digits);
            dp.tran.z = Math.Round(dp.tran.z, digits);
            dp.rpy.rx = Math.Round(dp.rpy.rx, digits);
            dp.rpy.ry = Math.Round(dp.rpy.ry, digits);
            dp.rpy.rz = Math.Round(dp.rpy.rz, digits);
        }

        #endregion

   
    }
}
