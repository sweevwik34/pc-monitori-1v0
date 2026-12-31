using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Data.Sqlite;

namespace PCMonitor
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
        }
    }

    public class TabModule
    {
        public int Index { get; set; }
        public string Title { get; set; } = "";
        public Func<string>? DataLoader { get; set; }
        public string? CachedContent { get; set; }
    }

    public class MainForm : Form
    {
        private readonly string dbPath = Path.Combine(AppContext.BaseDirectory, "system_diag.db");
        private readonly List<TabModule> modules = new List<TabModule>();
        private ListBox lstTabs = null!;
        private TextBox txtSearch = null!;
        private Panel pnlContentHost = null!;
        private Panel pnlBenchView = null!;
        private Panel pnlDbView = null!;
        private TextBox txtModuleOutput = null!;
        private TextBox txtDbOutput = null!;
        private Label lblActiveHeader = null!;

        private Label lblCpuLoad = null!;
        private Label lblRamLoad = null!;
        private Label lblTemp = null!;
        private Label lblUptime = null!;
        private Label lblBenchResult = null!;
        private MonoBar pbCpu = null!;
        private MonoBar pbRam = null!;
        private Button btnSingleCore = null!;
        private Button btnMultiCore = null!;
        private Button btnDiskBench = null!;
        private System.Windows.Forms.Timer updateTimer = null!;
        private PerformanceCounter? cpuCounter;

        public MainForm()
        {
            Text = "SYSTEM DIAGNOSTIC SUITE // 50 MODULES + SQLITE [MONO]";
            Size = new Size(920, 660);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.Black;
            ForeColor = Color.White;
            Font = new Font("Consolas", 9.5f);

            InitDatabase();
            RegisterAll50Modules();
            BuildMainLayout();
            InitCounters();

            updateTimer = new System.Windows.Forms.Timer();
            updateTimer.Interval = 1000;
            updateTimer.Tick += (s, e) => UpdateMetrics();
            updateTimer.Start();

            lstTabs.SelectedIndex = 0;
        }

        private void InitDatabase()
        {
            using var conn = new SqliteConnection($"Data Source={dbPath}");
            conn.Open();
            var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS BenchmarkHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Timestamp TEXT NOT NULL,
                    TestType TEXT NOT NULL,
                    ScoreText TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS SystemSnapshots (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Timestamp TEXT NOT NULL,
                    MachineName TEXT NOT NULL,
                    Summary TEXT NOT NULL
                );
            ";
            cmd.ExecuteNonQuery();
        }

        private void SaveBenchmarkToDb(string testType, string scoreText)
        {
            try
            {
                using var conn = new SqliteConnection($"Data Source={dbPath}");
                conn.Open();
                var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO BenchmarkHistory (Timestamp, TestType, ScoreText) VALUES ($ts, $type, $score)";
                cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                cmd.Parameters.AddWithValue("$type", testType);
                cmd.Parameters.AddWithValue("$score", scoreText);
                cmd.ExecuteNonQuery();
            }
            catch { }
        }

        private void SaveSnapshotToDb()
        {
            try
            {
                using var conn = new SqliteConnection($"Data Source={dbPath}");
                conn.Open();
                var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO SystemSnapshots (Timestamp, MachineName, Summary) VALUES ($ts, $pc, $sum)";
                cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                cmd.Parameters.AddWithValue("$pc", Environment.MachineName);
                cmd.Parameters.AddWithValue("$sum", $"OS: {Environment.OSVersion} | User: {Environment.UserName} | Cores: {Environment.ProcessorCount}");
                cmd.ExecuteNonQuery();
                RefreshDbView();
                MessageBox.Show("Снимок системы записан в SQLite!", "SQLite DB", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка БД: {ex.Message}");
            }
        }

        private void RefreshDbView()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"ФАЙЛ БАЗЫ ДАННЫХ: {dbPath}");
            sb.AppendLine(new string('=', 65));
            try
            {
                using var conn = new SqliteConnection($"Data Source={dbPath}");
                conn.Open();

                sb.AppendLine("\n[ ИСТОРИЯ ТЕСТОВ ПРОИЗВОДИТЕЛЬНОСТИ ]");
                var cmd1 = conn.CreateCommand();
                cmd1.CommandText = "SELECT Id, Timestamp, TestType, ScoreText FROM BenchmarkHistory ORDER BY Id DESC LIMIT 30";
                using (var r1 = cmd1.ExecuteReader())
                {
                    bool any = false;
                    while (r1.Read())
                    {
                        any = true;
                        sb.AppendLine($"#{r1.GetInt32(0)} | {r1.GetString(1)} | {r1.GetString(2)} -> {r1.GetString(3)}");
                    }
                    if (!any) sb.AppendLine("Записей пока нет. Запустите любой тест во вкладке 01.");
                }

                sb.AppendLine("\n[ СОХРАНЁННЫЕ СНИМКИ СИСТЕМЫ ]");
                var cmd2 = conn.CreateCommand();
                cmd2.CommandText = "SELECT Id, Timestamp, MachineName, Summary FROM SystemSnapshots ORDER BY Id DESC LIMIT 20";
                using (var r2 = cmd2.ExecuteReader())
                {
                    bool any = false;
                    while (r2.Read())
                    {
                        any = true;
                        sb.AppendLine($"#{r2.GetInt32(0)} | {r2.GetString(1)} | ПК: {r2.GetString(2)} | {r2.GetString(3)}");
                    }
                    if (!any) sb.AppendLine("Снимков пока нет. Нажмите кнопку сохранения снимка выше.");
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine($"Ошибка чтения SQLite: {ex.Message}");
            }
            txtDbOutput.Text = sb.ToString();
        }

        private void BuildMainLayout()
        {
            var header = new Label();
            header.Text = "  ■ SYSTEM DIAGNOSTIC TERMINAL // 50 MODULES + SQLITE DATABASE";
            header.Location = new Point(12, 10);
            header.Size = new Size(880, 32);
            header.BackColor = Color.White;
            header.ForeColor = Color.Black;
            header.Font = new Font("Consolas", 10.5f, FontStyle.Bold);
            header.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(header);

            txtSearch = new TextBox();
            txtSearch.Location = new Point(12, 50);
            txtSearch.Size = new Size(260, 24);
            txtSearch.BackColor = Color.Black;
            txtSearch.ForeColor = Color.White;
            txtSearch.BorderStyle = BorderStyle.FixedSingle;
            txtSearch.PlaceholderText = "Поиск среди 50 вкладок...";
            txtSearch.TextChanged += (s, e) => FilterModules(txtSearch.Text);
            Controls.Add(txtSearch);

            lstTabs = new ListBox();
            lstTabs.Location = new Point(12, 80);
            lstTabs.Size = new Size(260, 525);
            lstTabs.BackColor = Color.Black;
            lstTabs.ForeColor = Color.White;
            lstTabs.BorderStyle = BorderStyle.FixedSingle;
            lstTabs.Font = new Font("Consolas", 9f);
            lstTabs.IntegralHeight = false;
            lstTabs.SelectedIndexChanged += LstTabs_SelectedIndexChanged;
            Controls.Add(lstTabs);

            foreach (var m in modules) lstTabs.Items.Add(m.Title);

            lblActiveHeader = new Label();
            lblActiveHeader.Text = "01. МОНИТОРИНГ И ТЕСТЫ";
            lblActiveHeader.Location = new Point(282, 50);
            lblActiveHeader.Size = new Size(610, 24);
            lblActiveHeader.BackColor = Color.Black;
            lblActiveHeader.ForeColor = Color.White;
            lblActiveHeader.BorderStyle = BorderStyle.FixedSingle;
            lblActiveHeader.Font = new Font("Consolas", 9.5f, FontStyle.Bold);
            lblActiveHeader.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblActiveHeader);

            pnlContentHost = new Panel();
            pnlContentHost.Location = new Point(282, 80);
            pnlContentHost.Size = new Size(610, 525);
            pnlContentHost.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(pnlContentHost);

            txtModuleOutput = new TextBox();
            txtModuleOutput.Multiline = true;
            txtModuleOutput.ReadOnly = true;
            txtModuleOutput.ScrollBars = ScrollBars.Both;
            txtModuleOutput.WordWrap = false;
            txtModuleOutput.Dock = DockStyle.Fill;
Используйте код с осторожностью.
txtModuleOutput.BackColor = Color.Black;
txtModuleOutput.ForeColor = Color.White;
txtModuleOutput.BorderStyle = BorderStyle.None;
txtModuleOutput.Font = new Font("Consolas", 9.5f);
pnlContentHost.Controls.Add(txtModuleOutput);
BuildBenchPanel();
BuildDbPanel();
}
private void BuildBenchPanel()
{
pnlBenchView = new Panel();
pnlBenchView.Dock = DockStyle.Fill;
pnlBenchView.BackColor = Color.Black;
pnlContentHost.Controls.Add(pnlBenchView);
lblCpuLoad = CreateLabel("[ ЗАГРУЗКА CPU: 0% ]", 15, 15, pnlBenchView);
pbCpu = new MonoBar();
pbCpu.Location = new Point(15, 40);
pbCpu.Size = new Size(575, 24);
pnlBenchView.Controls.Add(pbCpu);
lblRamLoad = CreateLabel("[ ЗАГРУЗКА ОЗУ: 0% ]", 15, 78, pnlBenchView);
pbRam = new MonoBar();
pbRam.Location = new Point(15, 103);
pbRam.Size = new Size(575, 24);
pnlBenchView.Controls.Add(pbRam);
lblTemp = CreateLabel("■ ТЕМПЕРАТУРА: проверка датчиков...", 15, 142, pnlBenchView);
lblUptime = CreateLabel("■ ВРЕМЯ РАБОТЫ ПК: расчёт...", 15, 170, pnlBenchView);
btnSingleCore = CreateMonoButton("▶ ТЕСТ 1 ЯДРА CPU (4 СЕК)", 15, 215, 280, 40);
btnSingleCore.Click += async (s, e) => await RunCpuBenchAsync(true);
pnlBenchView.Controls.Add(btnSingleCore);
btnMultiCore = CreateMonoButton("▶ ТЕСТ ВСЕХ ЯДЕР CPU (4 СЕК)", 310, 215, 280, 40);
btnMultiCore.Click += async (s, e) => await RunCpuBenchAsync(false);
pnlBenchView.Controls.Add(btnMultiCore);
btnDiskBench = CreateMonoButton("▶ ТЕСТ СКОРОСТИ ДИСКА (ЗАПИСЬ / ЧТЕНИЕ 256 МБ)", 15, 268, 575, 40);
btnDiskBench.Click += async (s, e) => await RunDiskBenchAsync();
pnlBenchView.Controls.Add(btnDiskBench);
lblBenchResult = new Label();
lblBenchResult.Text = "РЕЗУЛЬТАТ: выберите тест (все результаты пишутся в SQLite)";
lblBenchResult.Location = new Point(15, 325);
lblBenchResult.Size = new Size(575, 80);
lblBenchResult.BorderStyle = BorderStyle.FixedSingle;
lblBenchResult.TextAlign = ContentAlignment.MiddleCenter;
lblBenchResult.Font = new Font("Consolas", 10f, FontStyle.Bold);
pnlBenchView.Controls.Add(lblBenchResult);
}
private void BuildDbPanel()
{
pnlDbView = new Panel();
pnlDbView.Dock = DockStyle.Fill;
pnlDbView.BackColor = Color.Black;
pnlDbView.Visible = false;
pnlContentHost.Controls.Add(pnlDbView);
var btnSnap = CreateMonoButton("💾 ЗАПИСАТЬ СНИМОК ПК В SQLITE", 10, 10, 285, 34);
btnSnap.Click += (s, e) => SaveSnapshotToDb();
pnlDbView.Controls.Add(btnSnap);
var btnClear = CreateMonoButton("🗑 ОЧИСТИТЬ БАЗУ SQLITE", 305, 10, 290, 34);
btnClear.Click += (s, e) =>
{
using var conn = new SqliteConnection($"Data Source={dbPath}");
conn.Open();
var cmd = conn.CreateCommand();
cmd.CommandText = "DELETE FROM BenchmarkHistory; DELETE FROM SystemSnapshots;";
cmd.ExecuteNonQuery();
RefreshDbView();
};
pnlDbView.Controls.Add(btnClear);
txtDbOutput = new TextBox();
txtDbOutput.Multiline = true;
txtDbOutput.ReadOnly = true;
txtDbOutput.ScrollBars = ScrollBars.Vertical;
txtDbOutput.Location = new Point(10, 54);
txtDbOutput.Size = new Size(585, 458);
txtDbOutput.BackColor = Color.Black;
txtDbOutput.ForeColor = Color.White;
txtDbOutput.BorderStyle = BorderStyle.FixedSingle;
txtDbOutput.Font = new Font("Consolas", 9f);
pnlDbView.Controls.Add(txtDbOutput);
}
private void FilterModules(string query)
{
lstTabs.Items.Clear();
var filtered = string.IsNullOrWhiteSpace(query)
? modules
: modules.Where(m => m.Title.Contains(query, StringComparison.OrdinalIgnoreCase));
foreach (var m in filtered) lstTabs.Items.Add(m.Title);
}
private void LstTabs_SelectedIndexChanged(object? sender, EventArgs e)
{
if (lstTabs.SelectedItem == null) return;
string selectedTitle = lstTabs.SelectedItem.ToString()!;
var mod = modules.FirstOrDefault(m => m.Title == selectedTitle);
if (mod == null) return;
lblActiveHeader.Text = $" {mod.Title}";
pnlBenchView.Visible = mod.Index == 1;
pnlDbView.Visible = mod.Index == 2;
txtModuleOutput.Visible = mod.Index > 2;
if (mod.Index == 2)
{
RefreshDbView();
}
else if (mod.Index > 2)
{
if (mod.CachedContent == null && mod.DataLoader != null)
{
txtModuleOutput.Text = "Загрузка данных модуля...";
Application.DoEvents();
mod.CachedContent = mod.DataLoader();
}
txtModuleOutput.Text = mod.CachedContent ?? "Нет данных";
}
}
private void RegisterAll50Modules()
{
var m1 = new TabModule();
m1.Index = 1;
m1.Title = "01. МОНИТОРИНГ И ТЕСТЫ";
modules.Add(m1);
var m2 = new TabModule();
m2.Index = 2;
m2.Title = "02. БАЗА ДАННЫХ SQLITE";
modules.Add(m2);
AddWmiModule(3, "03. ПРОЦЕССОР (CPU)", "Win32_Processor", 20, @"root\cimv2", "Name,Manufacturer,SocketDesignation,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,CurrentClockSpeed,L2CacheSize,L3CacheSize,ProcessorId");
AddWmiModule(4, "04. ВИДЕОКАРТА (GPU)", "Win32_VideoController", 20, @"root\cimv2", "Name,VideoProcessor,AdapterRAM,DriverVersion,DriverDate,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate,VideoModeDescription");
AddWmiModule(5, "05. МАТЕРИНСКАЯ ПЛАТА", "Win32_BaseBoard", 20, @"root\cimv2", "Manufacturer,Product,Version,SerialNumber,Status");
AddWmiModule(6, "06. BIOS И ПРОШИВКА", "Win32_BIOS", 20, @"root\cimv2", "Manufacturer,Name,SMBIOSBIOSVersion,ReleaseDate,SerialNumber");
AddWmiModule(7, "07. МОДУЛИ ОЗУ (RAM)", "Win32_PhysicalMemory", 20, @"root\cimv2", "DeviceLocator,BankLabel,Capacity,Speed,Manufacturer,PartNumber,SerialNumber");
AddWmiModule(8, "08. КОНТРОЛЛЕР ПАМЯТИ", "Win32_PhysicalMemoryArray", 20, @"root\cimv2", "MaxCapacity,MemoryDevices,Use");
AddWmiModule(9, "09. КЭШ ПРОЦЕССОРА", "Win32_CacheMemory", 20, @"root\cimv2", "Purpose,InstalledSize,MaxCacheSize,Level");
AddWmiModule(10, "10. ФИЗИЧЕСКИЕ ДИСКИ", "Win32_DiskDrive", 20, @"root\cimv2", "Model,InterfaceType,MediaType,Size,Partitions,SerialNumber,FirmwareRevision");
AddCustomModule(11, "11. ЛОГИЧЕСКИЕ РАЗДЕЛЫ", () =>
{
var sb = new StringBuilder();
foreach (var d in DriveInfo.GetDrives().Where(x => x.IsReady))
{
double total = Math.Round(d.TotalSize / (1024.0 * 1024 * 1024), 2);
double free = Math.Round(d.AvailableFreeSpace / (1024.0 * 1024 * 1024), 2);
sb.AppendLine($"Диск {d.Name} [{d.VolumeLabel}] | ФС: {d.DriveFormat} | Тип: {d.DriveType}");
sb.AppendLine($"   Всего: {total} ГБ | Свободно: {free} ГБ | Занято: {Math.Round(total - free, 2)} ГБ\n");
}
return sb.ToString();
});
AddWmiModule(12, "12. РАЗДЕЛЫ ДИСКОВ (WMI)", "Win32_DiskPartition", 30, @"root\cimv2", "Name,Type,Size,Bootable,PrimaryPartition");
AddWmiModule(13, "13. ОПЕРАЦИОННАЯ СИСТЕМА", "Win32_OperatingSystem", 10, @"root\cimv2", "Caption,Version,BuildNumber,OSArchitecture,InstallDate,LastBootUpTime,SerialNumber,SystemDirectory");
AddWmiModule(14, "14. КОМПЬЮТЕР И ДОМЕН", "Win32_ComputerSystem", 10, @"root\cimv2", "Name,Manufacturer,Model,SystemType,Domain,Workgroup,TotalPhysicalMemory,UserName");
AddWmiModule(15, "15. УЧЁТНЫЕ ЗАПИСИ ПК", "Win32_UserAccount", 30, @"root\cimv2", "Name,FullName,Domain,LocalAccount,Disabled,Lockout,SID");
AddWmiModule(16, "16. ГРУППЫ ПОЛЬЗОВАТЕЛЕЙ", "Win32_Group", 40, @"root\cimv2", "Name,Description,Domain,SID");
AddWmiModule(17, "17. ПРОФИЛИ НА ДИСКЕ", "Win32_UserProfile", 30, @"root\cimv2", "LocalPath,SID,Loaded,Special");
AddWmiModule(18, "18. АКТИВНЫЕ СЕАНСЫ", "Win32_LogonSession", 30, @"root\cimv2", "LogonId,LogonType,StartTime,AuthenticationPackage");
AddWmiModule(19, "19. АВТОЗАГРУЗКА WINDOWS", "Win32_StartupCommand", 40, @"root\cimv2", "Name,Command,Location,User");
AddCustomModule(20, "20. ПЕРЕМЕННЫЕ СРЕДЫ", () =>
{
var sb = new StringBuilder();
foreach (System.Collections.DictionaryEntry env in Environment.GetEnvironmentVariables())
sb.AppendLine($"{env.Key} = {env.Value}");
return sb.ToString();
});
AddCustomModule(21, "21. СЕТЕВЫЕ АДАПТЕРЫ", () =>
{
var sb = new StringBuilder();
foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
{
sb.AppendLine($"■ {ni.Name} ({ni.Description})");
sb.AppendLine($"  Статус: {ni.OperationalStatus} | Тип: {ni.NetworkInterfaceType} | MAC: {ni.GetPhysicalAddress()} | Скорость: {ni.Speed / 1_000_000} Мбит/с\n");
}
return sb.ToString();
});
AddCustomModule(22, "22. IP-АДРЕСА И ШЛЮЗЫ", () =>
{
var sb = new StringBuilder();
foreach (var ni in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
{
sb.AppendLine($"Адаптер: {ni.Name}");
var props = ni.GetIPProperties();
foreach (var ip in props.UnicastAddresses) sb.AppendLine($"  IP: {ip.Address}");
foreach (var gw in props.GatewayAddresses) sb.AppendLine($"  Шлюз: {gw.Address}");
foreach (var dns in props.DnsAddresses) sb.AppendLine($"  DNS: {dns}");
sb.AppendLine();
}
return sb.ToString();
});
AddCustomModule(23, "23. АКТИВНЫЕ TCP-ПОРТЫ", () =>
{
var sb = new StringBuilder();
var props = IPGlobalProperties.GetIPGlobalProperties();
foreach (var ep in props.GetActiveTcpListeners().Take(100))
sb.AppendLine($"TCP LISTENING -> {ep.Address}:{ep.Port}");
return sb.ToString();
});
AddCustomModule(24, "24. АКТИВНЫЕ UDP-ПОРТЫ", () =>
{
var sb = new StringBuilder();
var props = IPGlobalProperties.GetIPGlobalProperties();
foreach (var ep in props.GetActiveUdpListeners().Take(100))
sb.AppendLine($"UDP LISTENING -> {ep.Address}:{ep.Port}");
return sb.ToString();
});
AddCustomModule(25, "25. TCP-СОЕДИНЕНИЯ", () =>
{
var sb = new StringBuilder();
var props = IPGlobalProperties.GetIPGlobalProperties();
foreach (var c in props.GetActiveTcpConnections().Take(100))
sb.AppendLine($"{c.LocalEndPoint} <--> {c.RemoteEndPoint} [{c.State}]");
return sb.ToString();
});
AddWmiModule(26, "26. ТАБЛИЦА МАРШРУТОВ", "Win32_IP4RouteTable", 40, @"root\cimv2", "Destination,Mask,NextHop,Metric1");
AddWmiModule(27, "27. СЕТЕВЫЕ ПРОТОКОЛЫ", "Win32_NetworkProtocol", 30, @"root\cimv2", "Name,Description,ConnectionlessService");
AddWmiModule(28, "28. ОБЩИЕ ПАПКИ (SHARES)", "Win32_Share", 30, @"root\cimv2", "Name,Path,Description");
AddWmiModule(29, "29. ЗВУКОВЫЕ УСТРОЙСТВА", "Win32_SoundDevice", 20, @"root\cimv2", "Name,Manufacturer,Status");
AddWmiModule(30, "30. МОНИТОРЫ И ЭКРАНЫ", "Win32_DesktopMonitor", 20, @"root\cimv2", "Name,MonitorManufacturer,ScreenWidth,ScreenHeight");
AddWmiModule(31, "31. КЛАВИАТУРЫ", "Win32_Keyboard", 20, @"root\cimv2", "Name,Description,NumberOfFunctionKeys");
AddWmiModule(32, "32. МЫШИ И УКАЗАТЕЛИ", "Win32_PointingDevice", 20, @"root\cimv2", "Name,Manufacturer,NumberOfButtons");
AddWmiModule(33, "33. USB-КОНТРОЛЛЕРЫ", "Win32_USBController", 30, @"root\cimv2", "Name,Manufacturer,Status");
AddWmiModule(34, "34. USB-ХАБЫ", "Win32_USBHub", 30, @"root\cimv2", "Name,DeviceID,Status");
AddWmiModule(35, "35. PNP-УСТРОЙСТВА (ТОП-60)", "Win32_PnPEntity", 60, @"root\cimv2", "Name,Manufacturer,ClassGuid,Status");
AddWmiModule(36, "36. СЛОТЫ РАСШИРЕНИЯ", "Win32_SystemSlot", 30, @"root\cimv2", "SlotDesignation,CurrentUsage,Status");
AddWmiModule(37, "37. ПОРТЫ ПЛАТЫ", "Win32_PortConnector", 40, @"root\cimv2", "InternalReferenceDesignator,ExternalReferenceDesignator");
AddWmiModule(38, "38. БАТАРЕЯ / ПИТАНИЕ", "Win32_Battery", 10, @"root\cimv2", "Name,EstimatedChargeRemaining,BatteryStatus");
AddWmiModule(39, "39. ПЛАНЫ ЭЛЕКТРОПИТАНИЯ", "Win32_PowerPlan", 20, @"root\cimv2\power", "ElementName,IsActive");
AddWmiModule(40, "40. СИСТЕМНЫЕ СЛУЖБЫ (ТОП-60)", "Win32_Service", 60, @"root\cimv2", "Name,DisplayName,State,StartMode");
AddWmiModule(41, "41. ДРАЙВЕРЫ ЯДРА (ТОП-60)", "Win32_SystemDriver", 60, @"root\cimv2", "Name,DisplayName,State,PathName");
AddCustomModule(42, "42. ПРОЦЕССЫ ПО ПАМЯТИ", () =>
{
var sb = new StringBuilder();
var procs = Process.GetProcesses()
.OrderByDescending(p => { try { return p.WorkingSet64; } catch { return 0; } })
.Take(60);
foreach (var p in procs)
{
try { sb.AppendLine($"{p.ProcessName,-30} | PID: {p.Id,-6} | ОЗУ: {Math.Round(p.WorkingSet64 / (1024.0 * 1024), 1),7} МБ"); }
catch { }
}
return sb.ToString();
});
AddCustomModule(43, "43. ПРОЦЕССЫ ПО ПОТОКАМ", () =>
{
var sb = new StringBuilder();
var procs = Process.GetProcesses()
.OrderByDescending(p => { try { return p.Threads.Count; } catch { return 0; } })
.Take(60);
foreach (var p in procs)
{
try { sb.AppendLine($"{p.ProcessName,-30} | PID: {p.Id,-6} | Потоков: {p.Threads.Count}"); }
catch { }
}
return sb.ToString();
});
AddWmiModule(44, "44. КОДЕКИ АУДИО/ВИДЕО", "Win32_CodecFile", 40, @"root\cimv2", "Name,Description,Version");
AddWmiModule(45, "45. ФАЙЛ ПОДКАЧКИ (PAGEFILE)", "Win32_PageFileUsage", 10, @"root\cimv2", "Name,AllocatedBaseSize,CurrentUsage,PeakUsage");
AddWmiModule(46, "46. ОБНОВЛЕНИЯ WINDOWS (KB)", "Win32_QuickFixEngineering", 50, @"root\cimv2", "HotFixID,Description,InstalledOn");
AddWmiModule(47, "47. ЧАСОВОЙ ПОЯС", "Win32_TimeZone", 10, @"root\cimv2", "Caption,StandardName,Bias");
AddWmiModule(48, "48. ПРИНТЕРЫ", "Win32_Printer", 20, @"root\cimv2", "Name,DriverName,PortName,Default");
AddWmiModule(49, "49. КОРПУС СИСТЕМНОГО БЛОКА", "Win32_SystemEnclosure", 10, @"root\cimv2", "Manufacturer,ChassisTypes,SerialNumber");
AddCustomModule(50, "50. О ПРОГРАММЕ И .NET", () =>
{
var sb = new StringBuilder();
sb.AppendLine("=== SYSTEM DIAGNOSTIC SUITE [MONO EDITION] ===");
sb.AppendLine($"Версия .NET Runtime: {Environment.Version}");
sb.AppendLine($"64-битный процесс: {Environment.Is64BitProcess}");
sb.AppendLine($"Путь запуска: {AppContext.BaseDirectory}");
sb.AppendLine($"База данных SQLite: {dbPath}");
sb.AppendLine($"Всего модулей диагностики: {modules.Count}");
return sb.ToString();
});
}
private void AddCustomModule(int idx, string title, Func loader)
{
var mod = new TabModule();
mod.Index = idx;
mod.Title = title;
mod.DataLoader = loader;
modules.Add(mod);
}
private void AddWmiModule(int idx, string title, string wmiClass, int limit, string scope, string propsCsv)
{
AddCustomModule(idx, title, () =>
{
var sb = new StringBuilder();
try
{
var propList = propsCsv.Split(',');
using var searcher = new ManagementObjectSearcher(scope, $"SELECT {propsCsv} FROM {wmiClass}");
int count = 0;
foreach (var obj in searcher.Get())
{
if (++count > limit) break;
sb.AppendLine($"--- Элемент #{count} ---");
foreach (var p in propList)
{
try
{
var val = obj[p];
if (val is System.Collections.IEnumerable enumerable && val is not string)
{
var items = new List();
foreach (var item in enumerable) items.Add(item?.ToString() ?? "");
sb.AppendLine($"  {p}: {string.Join(", ", items)}");
}
else if (val != null)
{
sb.AppendLine($"  {p}: {val.ToString()?.Trim()}");
}
}
catch { }
}
sb.AppendLine();
}
if (count == 0) sb.AppendLine("Данные для этого компонента отсутствуют в системе.");
}
catch (Exception ex)
{
sb.AppendLine($"Не удалось опросить {wmiClass}: {ex.Message}");
}
return sb.ToString();
});
}
private Label CreateLabel(string text, int x, int y, Control parent)
{
var lbl = new Label();
lbl.Text = text;
lbl.Location = new Point(x, y);
lbl.Size = new Size(575, 22);
lbl.ForeColor = Color.White;
parent.Controls.Add(lbl);
return lbl;
}
private Button CreateMonoButton(string text, int x, int y, int w, int h)
{
var btn = new Button();
btn.Text = text;
btn.Location = new Point(x, y);
btn.Size = new Size(w, h);
btn.FlatStyle = FlatStyle.Flat;
btn.BackColor = Color.White;
btn.ForeColor = Color.Black;
btn.Font = new Font("Consolas", 9f, FontStyle.Bold);
btn.Cursor = Cursors.Hand;
btn.FlatAppearance.BorderColor = Color.White;
btn.FlatAppearance.BorderSize = 1;
btn.MouseEnter += (s, e) => { btn.BackColor = Color.Black; btn.ForeColor = Color.White; };
btn.MouseLeave += (s, e) => { btn.BackColor = Color.White; btn.ForeColor = Color.Black; };
return btn;
}
private void InitCounters()
{
try
{
cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
cpuCounter.NextValue();
}
catch { }
}
private void UpdateMetrics()
{
if (cpuCounter != null)
{
int cpuVal = Math.Clamp((int)Math.Round(cpuCounter.NextValue()), 0, 100);
lblCpuLoad.Text = $"[ ЗАГРУЗКА CPU: {cpuVal}% ]";
pbCpu.Value = cpuVal;
}
try
{
using var osSearcher = new ManagementObjectSearcher("SELECT FreePhysicalMemory, TotalVisibleMemorySize FROM Win32_OperatingSystem");
foreach (var obj in osSearcher.Get())
{
ulong freeKb = Convert.ToUInt64(obj["FreePhysicalMemory"]);
ulong totalKb = Convert.ToUInt64(obj["TotalVisibleMemorySize"]);
ulong usedKb = totalKb - freeKb;
int pct = (int)Math.Round((double)usedKb / totalKb * 100);
lblRamLoad.Text = $"[ ЗАГРУЗКА ОЗУ: {pct}% ({Math.Round(usedKb / 1048576.0, 1)} / {Math.Round(totalKb / 1048576.0, 1)} ГБ) ]";
pbRam.Value = Math.Clamp(pct, 0, 100);
break;
}
}
catch { }
lblTemp.Text = $"■ ТЕМПЕРАТУРА: {GetTemperature()}";
var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
lblUptime.Text = $"■ ВРЕМЯ РАБОТЫ ПК: {up.Days}д {up.Hours}ч {up.Minutes}м {up.Seconds}с";
}
private string GetTemperature()
{
try
{
using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
foreach (var obj in searcher.Get())
{
double c = (Convert.ToDouble(obj["CurrentTemperature"]) / 10.0) - 273.15;
if (c > 0 && c < 130) return $"{c:F1} °C";
}
}
catch { }
return "Скрыто Windows (запустите от имени Администратора)";
}
private void SetButtons(bool state)
{
btnSingleCore.Enabled = state;
btnMultiCore.Enabled = state;
btnDiskBench.Enabled = state;
}
private async Task RunCpuBenchAsync(bool singleCore)
{
SetButtons(false);
lblBenchResult.Text = singleCore ? "ТЕСТ 1 ЯДРА (4 СЕК)..." : $"ТЕСТ ВСЕХ {Environment.ProcessorCount} ПОТОКОВ (4 СЕК)...";
long totalOps = await Task.Run(() =>
{
long ops = 0;
int threads = singleCore ? 1 : Environment.ProcessorCount;
var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
Parallel.For(0, threads, _ =>
{
long localOps = 0;
double x = 1.0001;
while (!cts.IsCancellationRequested)
{
for (int i = 1; i < 10000; i++)
{
x = Math.Sqrt(i * x) * Math.Sin(i);
if (double.IsNaN(x) || x == 0) x = 1.0001;
}
localOps++;
}
Interlocked.Add(ref ops, localOps);
});
return ops;
});
long score = totalOps / 4;
string mode = singleCore ? "CPU 1 ЯДРО" : "CPU ВСЕ ЯДРА";
string res = $"{score} БАЛЛОВ";
lblBenchResult.Text = $"{mode}: {res} (СОХРАНЕНО В SQLITE)";
SaveBenchmarkToDb(mode, res);
SetButtons(true);
}
private async Task RunDiskBenchAsync()
{
SetButtons(false);
lblBenchResult.Text = "ТЕСТ ДИСКА (256 МБ)...";
var (wSpeed, rSpeed) = await Task.Run(() =>
{
string tmp = Path.Combine(Path.GetTempPath(), $"bench_{Guid.NewGuid()}.tmp");
var buf = (byte[])Array.CreateInstance(typeof(byte), 1048576);
new Random().NextBytes(buf);
try
{
var sw = Stopwatch.StartNew();
using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1048576, FileOptions.WriteThrough))
for (int i = 0; i < 256; i++) fs.Write(buf, 0, buf.Length);
sw.Stop();
double w = Math.Round(256 / sw.Elapsed.TotalSeconds, 1);
sw.Restart();
using (var fs = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.None, 1048576))
while (fs.Read(buf, 0, buf.Length) > 0) { }
sw.Stop();
double r = Math.Round(256 / sw.Elapsed.TotalSeconds, 1);
return (w, r);
}
finally { if (File.Exists(tmp)) File.Delete(tmp); }
});
string res = $"Запись: {wSpeed} МБ/с | Чтение: {rSpeed} МБ/с";
lblBenchResult.Text = $"ДИСК -> {res}\n(СОХРАНЕНО В SQLITE)";
SaveBenchmarkToDb("DISK 256MB", res);
SetButtons(true);
}
}
public class MonoBar : Control
{
private int _val;
public int Value { get => _val; set { _val = Math.Clamp(value, 0, 100); Invalidate(); } }
public MonoBar() => DoubleBuffered = true;
protected override void OnPaint(PaintEventArgs e)
{
e.Graphics.Clear(Color.Black);
using var pen = new Pen(Color.White, 1);
e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
int w = (int)((Width - 4) * (_val / 100.0));
if (w > 0)
{
using var brush = new SolidBrush(Color.White);
e.Graphics.FillRectangle(brush, 2, 2, w, Height - 4);
}
}
}
}
