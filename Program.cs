using Spectre.Console;
using Spectre.Console.Rendering;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ParkingReservationSystem
{
    // ------------------ ABSTRACT USER CLASS ------------------
    abstract class User
    {
        public string Username { get; protected set; }
        protected User(string username) { Username = username; }
        public abstract void ShowMenu(ParkingManager manager);
    }

    static class AppState
    {
        public static UsersManager? Users;
    }

    // ------------------ ADMIN CLASS ------------------
    class Admin : User
    {
        private const string AdminPassword = "admin123";
        public Admin(string username) : base(username) { }
        public static bool ValidatePassword(string input) => input == AdminPassword;

        public override void ShowMenu(ParkingManager manager)
        {
            while (true)
            {
                manager.AutoReleaseExpiredSpots();
                UI.RenderHeader($"ADMIN MENU ({Username})");

                UI.TypewriterWrite("[1] Add Parking Spot");
                UI.TypewriterWrite("[2] Edit Parking Spot");
                UI.TypewriterWrite("[3] Delete Parking Spot");
                UI.TypewriterWrite("[4] View Parking Map");
                UI.TypewriterWrite("[5] Manage Users");
                UI.TypewriterWrite("[6] Logout");

                var choice = UI.Prompt("Select:");
                switch (choice)
                {
                    case "1": manager.AddSpot(); break;
                    case "2": manager.EditSpot(); break;
                    case "3": manager.DeleteSpot(); break;
                    case "4": manager.ShowMapUI(this); break;
                    case "5":
                        ManageUsers();
                        break;
                    case "6": return;
                    default: UI.TypewriterWrite("Invalid option."); break;
                }
            }
        }

        private void ManageUsers()
        {
            var usersMgr = AppState.Users;
            if (usersMgr == null)
            {
                UI.TypewriterWrite("User management is not available.");
                UI.WaitForKey();
                return;
            }

            while (true)
            {
                UI.RenderHeader("USER MANAGEMENT");
                var table = new Table().Border(TableBorder.Minimal);
                table.AddColumn("Username");
                table.AddColumn("Role");
                foreach (var u in usersMgr.ListUsers()) table.AddRow(u.Username, u.Role);
                AnsiConsole.Write(table);

                UI.TypewriterWrite("Actions: [D]elete user  [B]ack", 0);
                var choice = UI.Prompt("Select (D/B):").Trim().ToUpperInvariant();
                if (choice == "B") break;
                if (choice == "D")
                {
                    var pick = AnsiConsole.Prompt(new SelectionPrompt<string>().Title("Select user to delete").AddChoices(usersMgr.ListUsers().Select(x => x.Username)));
                    if (string.IsNullOrWhiteSpace(pick)) continue;
                    var confirm = AnsiConsole.Confirm($"Confirm delete user '{pick}'?");
                    if (!confirm) { UI.TypewriterWrite("Delete cancelled."); UI.WaitForKey(); continue; }
                    if (usersMgr.DeleteUser(pick, out var msg)) UI.TypewriterWrite(msg); else UI.TypewriterWrite(msg);
                    UI.WaitForKey();
                }
                else
                {
                    UI.TypewriterWrite("Unknown action.");
                }
            }
        }
    }

    // ------------------ PARKING MANAGER USER ------------------
    class ParkingManagerUser : User
    {
        private const string ManagerPassword = "manager123";
        public ParkingManagerUser(string username) : base(username) { }
        public static bool ValidatePassword(string input) => input == ManagerPassword;

        public override void ShowMenu(ParkingManager manager)
        {
            while (true)
            {
                manager.AutoReleaseExpiredSpots();
                UI.RenderHeader($"PARKING MANAGER MENU ({Username})");
                UI.TypewriterWrite("[1] Edit Parking Spot");
                UI.TypewriterWrite("[2] View Parking Map");
                UI.TypewriterWrite("[3] Reserve a Spot (for someone)");
                UI.TypewriterWrite("[4] Release a Spot");
                UI.TypewriterWrite("[5] Logout");

                var choice = UI.Prompt("Select:");
                switch (choice)
                {
                    case "1": manager.EditSpot(); break;
                    case "2": manager.ShowMapUI(this); break;
                    case "3": manager.ReserveSpot(this); break;
                    case "4": manager.ReleaseSpot(Username); break;
                    case "5": return;
                    default: UI.TypewriterWrite("Invalid option."); break;
                }
            }
        }
    }

    // ------------------ STUDENT OR EMPLOYEE CLASS ------------------
    class StudentOrEmployee : User
    {
        public StudentOrEmployee(string username) : base(username) { }

        public override void ShowMenu(ParkingManager manager)
        {
            while (true)
            {
                manager.AutoReleaseExpiredSpots();
                UI.RenderHeader($"STUDENT/EMPLOYEE MENU ({Username})");
                UI.TypewriterWrite("[1] View Parking Map");
                UI.TypewriterWrite("[2] Reserve a Spot");
                UI.TypewriterWrite("[3] Release My Spot");
                UI.TypewriterWrite("[4] View My Reservation");
                UI.TypewriterWrite("[5] Logout");

                var choice = UI.Prompt("Select:");
                switch (choice)
                {
                    case "1": manager.ShowMapUI(this); break;
                    case "2": manager.ReserveSpot(this); break;
                    case "3": manager.ReleaseSpot(Username); break;
                    case "4": manager.ShowMyReservation(Username); break;
                    case "5": return;
                    default: UI.TypewriterWrite("Invalid option."); break;
                }
            }
        }
    }

    // ------------------ PARKING SPOT CLASS ------------------
    class ParkingSpot
    {
        public int Number;
        public string Area = string.Empty;
        public string Type = string.Empty;
        public bool IsReserved;
        public string ReservedBy = string.Empty;
        public DateTime? ReservationEnd;

        public override string ToString()
        {
            string status = IsReserved ? $"Reserved by {ReservedBy} until {ReservationEnd}" : "Available";
            return $"[{Type}] {Area} - Spot {Number}: {status}";
        }

        public string ToCsv()
        {
            string end = ReservationEnd?.ToString("o") ?? "";
            return $"{Number},{FileHelper.EscapeCsv(Area)},{FileHelper.EscapeCsv(Type)},{IsReserved},{FileHelper.EscapeCsv(ReservedBy)},{FileHelper.EscapeCsv(end)}";
        }

        public static ParkingSpot FromCsv(string line)
        {
            var parts = FileHelper.ParseCsvLine(line);
            // tolerate legacy lines or missing fields
            var sp = new ParkingSpot();
            if (parts.Length > 0 && int.TryParse(parts[0], out var num)) sp.Number = num;
            if (parts.Length > 1) sp.Area = parts[1];
            if (parts.Length > 2) sp.Type = parts[2];
            if (parts.Length > 3 && bool.TryParse(parts[3], out var reserved)) sp.IsReserved = reserved;
            if (parts.Length > 4) sp.ReservedBy = parts[4];
            if (parts.Length > 5 && !string.IsNullOrWhiteSpace(parts[5]) && DateTime.TryParse(parts[5], out var dt)) sp.ReservationEnd = dt;
            return sp;
        }
    }

    // ------------------ UI using Spectre.Console ------------------
    static class UI
    {
        private static readonly string Green = "green";

        // Simplified write (instant)
        public static void TypewriterWrite(string text, int delay = 0)
        {
            if (string.IsNullOrEmpty(text))
            {
                AnsiConsole.WriteLine();
                return;
            }
            AnsiConsole.WriteLine(text);
        }

        public static string Prompt(string promptText)
        {
            var prompt = new TextPrompt<string>($"[green]{promptText}[/]").AllowEmpty();
            return AnsiConsole.Prompt(prompt) ?? string.Empty;
        }

        public static string PromptSecret(string promptText)
        {
            var prompt = new TextPrompt<string>($"[green]{promptText}[/]").Secret();
            return AnsiConsole.Prompt(prompt) ?? string.Empty;
        }

        public static void RenderHeader(string title)
        {
            var panel = new Panel(new Markup($"[bold {Green}]{title}[/]"))
            {
                Border = BoxBorder.Rounded,
                Padding = new Padding(1, 0),
                BorderStyle = new Style(foreground: Spectre.Console.Color.Green)
            };
            AnsiConsole.Clear();
            AnsiConsole.Write(panel);
            Console.WriteLine();
        }

        public static void WaitForKey(string message = "Press any key to continue...")
        {
            try
            {
                AnsiConsole.WriteLine(message);
                while (Console.KeyAvailable) Console.ReadKey(true);
                Console.ReadKey(true);
            }
            catch { }
        }
        // Map Style C: Table Grid
        public static void RenderParkingMapTable(
            List<ParkingSpot> spots,
            string area,
            string type,
            int columns = 4,
            int? highlightSpot = null)
        {
            if (spots == null || spots.Count == 0)
            {
                TypewriterWrite("── No spots to display ──");
                return;
            }

            // We'll display spots in a table grid. Each cell is a seat with markup.
            int perPage = 20;
            int totalPages = (int)Math.Ceiling(spots.Count / (double)perPage);
            int currentPage = 1;
            bool exit = false;

            while (!exit)
            {
                AnsiConsole.Clear();

                // Header panel
                var header = new Panel(new Markup($"[bold {Green}]CIT-U PARKING TERMINAL[/]\n[green]Area:[/] {area}   [green]Type:[/] {type}   [green]Page:[/] {currentPage}/{totalPages}"))
                {
                    Border = BoxBorder.Square,
                    BorderStyle = new Style(foreground: Spectre.Console.Color.Green),
                    Padding = new Padding(1, 1)
                };
                AnsiConsole.Write(header);
                AnsiConsole.WriteLine();

                // Legend
                var legend = new Table().NoBorder();
                legend.AddColumn(new TableColumn(new Markup($"[bold {Green}]Legend[/]")));
                legend.AddColumn(new TableColumn(new Markup($"[green][[O]][/] Available")) { Width = 20 });
                legend.AddColumn(new TableColumn(new Markup($"[red][[X]][/] Reserved")) { Width = 20 });
                legend.AddColumn(new TableColumn(new Markup($"[yellow][[*]][/] You")) { Width = 10 });
                legend.AddRow("", "", "", "");
                AnsiConsole.Write(legend);
                AnsiConsole.WriteLine();

                // page data
                var pageSpots = spots.OrderBy(s => s.Number).Skip((currentPage - 1) * perPage).Take(perPage).ToList();
                int rows = (int)Math.Ceiling(pageSpots.Count / (double)columns);

                // Build table with 'columns' number of columns
                var table = new Table().Border(TableBorder.Square).BorderColor(Spectre.Console.Color.Green);
                for (int c = 0; c < columns; c++)
                    table.AddColumn(new TableColumn($""));

                // Create rows
                for (int r = 0; r < rows; r++)
                {
                    var cells = new List<Markup>();
                    for (int c = 0; c < columns; c++)
                    {
                        int idx = r * columns + c;
                        if (idx < pageSpots.Count)
                        {
                            var s = pageSpots[idx];
                            string symbol = s.IsReserved ? "X" : "O";
                            string display = $"[{s.Number:D2} {symbol}]";
                            var escaped = display.Replace("[", "[[").Replace("]", "]]");
                            if (highlightSpot.HasValue && s.Number == highlightSpot.Value)
                            {
                                // highlighted cell (yellow background-like effect using markup)
                                var m = new Markup($"[bold black on yellow]{escaped}[/]");
                                cells.Add(m);
                            }
                            else if (s.IsReserved)
                            {
                                var m = new Markup($"[bold red]{escaped}[/]");
                                cells.Add(m);
                            }
                            else
                            {
                                var m = new Markup($"[bold {Green}]{escaped}[/]");
                                cells.Add(m);
                            }
                        }
                        else
                        {
                            cells.Add(new Markup(" "));
                        }
                    }
                    table.AddRow(cells.Cast<IRenderable>().ToArray());
                }

                // Show the table
                AnsiConsole.Write(table);
                AnsiConsole.WriteLine();

                // Summary & reserved details
                int total = spots.Count;
                int reservedCount = spots.Count(s => s.IsReserved);
                int availableCount = total - reservedCount;
                var stats = new Markup($"[green]Total:[/] {total}   [green]Available:[/] {availableCount}   [green]Reserved:[/] {reservedCount}");
                AnsiConsole.Write(new Panel(stats) { Border = BoxBorder.Rounded, BorderStyle = new Style(foreground: Spectre.Console.Color.Green) });

                // Reserved details with countdown
                AnsiConsole.WriteLine();
                var reservedSpots = spots.Where(s => s.IsReserved).OrderBy(s => s.Number).ToList();
                if (reservedSpots.Any())
                {
                    var reservePanel = new Panel("[bold green]Active Reservations[/]");
                    reservePanel.BorderStyle = new Style(foreground: Spectre.Console.Color.Green);
                    AnsiConsole.Write(reservePanel);

                    var detailTable = new Table().Border(TableBorder.Minimal).HideHeaders();
                    detailTable.AddColumn("Spot");
                    detailTable.AddColumn("Reserved By");
                    detailTable.AddColumn("Time Left");

                    foreach (var rs in reservedSpots)
                    {
                        string timeLeft = "Expired";
                        if (rs.ReservationEnd.HasValue)
                        {
                            var rem = rs.ReservationEnd.Value - DateTime.Now;
                            timeLeft = rem.TotalSeconds > 0 ? $"{(int)rem.TotalMinutes:D2}m {rem.Seconds:D2}s" : "Expired";
                        }
                        detailTable.AddRow($"[[{rs.Number:D2}]]", rs.ReservedBy ?? "-", timeLeft);
                    }
                    AnsiConsole.Write(detailTable);
                }
                else
                {
                    AnsiConsole.MarkupLine("[green]No active reservations[/]");
                }

                // Footer actions
                AnsiConsole.WriteLine();
                UI.TypewriterWrite("Actions: (R)eserve  (L)ease  (V)iew details  (N)ext  (P)rev  (Q)uit", 0);

                // Wait for key press and handle with fade transition
                // Clear any buffered input from previous prompts so leftover keys don't trigger actions
                while (Console.KeyAvailable)
                {
                    Console.ReadKey(true);
                }
                // Use System.Console.ReadKey to reliably block for a fresh keypress
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.N && currentPage < totalPages)
                {
                    FadeTransition();
                    currentPage++;
                }
                else if (key.Key == ConsoleKey.P && currentPage > 1)
                {
                    FadeTransition();
                    currentPage--;
                }
                else if (key.Key == ConsoleKey.Q)
                {
                    exit = true;
                }
                else if (key.Key == ConsoleKey.R || key.Key == ConsoleKey.L || key.Key == ConsoleKey.V)
                {
                    // require pressing Enter to confirm action keys so accidental keystrokes don't immediately return
                    AnsiConsole.MarkupLine("Press [green]Enter[/] to confirm action or any other key to cancel...");
                    var confirm = Console.ReadKey(true);
                    if (confirm.Key == ConsoleKey.Enter)
                    {
                        // return control to caller to handle Reserve/Release/View operations.
                        return;
                    }
                    // otherwise ignore and continue loop
                }
                // otherwise loop (e.g., ignore other keys)
            }
        }

        private static void FadeTransition()
        {
            // Simple fade: short spinner for polish
            AnsiConsole.Status()
                .AutoRefresh(true)
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(new Style(foreground: Spectre.Console.Color.Green))
                .Start("Loading...", ctx => Thread.Sleep(250));
        }
    }
    // ------------------ PARKING MANAGER CLASS ------------------
    class ParkingManager
    {
        private readonly Dictionary<string, List<ParkingSpot>> spotsByArea = new(StringComparer.OrdinalIgnoreCase);
        private readonly string FilePath = FileHelper.GetDataPath("parking_data.csv");

        private static readonly Dictionary<string, string[]> AreasByType = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Motorcycle"] = new[] { "ALLIED", "NGE", "Tres de Abril" },
            ["Car"] = new[] { "RTL", "GLE", "ESPACIO", "Tres de Abril (C)" }
        };

        public ParkingManager() => LoadFromFile();

        private IEnumerable<ParkingSpot> AllSpots() => spotsByArea.Values.SelectMany(l => l);
        private ParkingSpot? GetSpot(string? area, int number) => string.IsNullOrWhiteSpace(area) ? null : (spotsByArea.TryGetValue(area.Trim(), out var list) ? list.FirstOrDefault(s => s.Number == number) : null);

        // Prompts
        private string? SelectType()
        {
            UI.RenderHeader("SELECT VEHICLE TYPE");
            var choice = AnsiConsole.Prompt(new SelectionPrompt<string>()
                .Title("[green]Select vehicle type[/]")
                .AddChoices(new[] { "Motorcycle", "Car" }));
            return choice;
        }

        private string? SelectAreaForType(string? type)
        {
            if (type == null) return null;
            var areas = AreasByType.ContainsKey(type) ? AreasByType[type].ToList() : new List<string>();
            if (!areas.Any())
            {
                UI.TypewriterWrite("No predefined areas for this type.");
                return null;
            }

            UI.RenderHeader($"AREAS FOR {type.ToUpper()}");
            var sel = AnsiConsole.Prompt(new SelectionPrompt<string>()
                .Title($"[green]Choose an area for {type}[/]")
                .AddChoices(areas));
            return sel;
        }

        public void AddSpot()
        {
            try
            {
                var type = SelectType(); if (type == null) return;
                var area = SelectAreaForType(type); if (string.IsNullOrWhiteSpace(area)) return;
                var number = AnsiConsole.Prompt(new TextPrompt<int>("[green]Enter spot number (unique within the area):[/]"));
                if (!spotsByArea.TryGetValue(area, out var list)) { list = new List<ParkingSpot>(); spotsByArea[area] = list; }
                if (list.Any(s => s.Number == number)) { UI.TypewriterWrite($"Spot number {number} already exists in area {area}."); return; }
                list.Add(new ParkingSpot { Number = number, Type = type, Area = area, IsReserved = false, ReservedBy = string.Empty, ReservationEnd = null });
                UI.TypewriterWrite($"Spot {number} ({type}) added successfully to {area}.");
                SaveToFile();
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); UI.WaitForKey(); }
        }

        public void EditSpot()
        {
            try
            {
                var area = AnsiConsole.Prompt(new TextPrompt<string>("[green]Enter area of spot to edit:[/]").AllowEmpty());
                var number = AnsiConsole.Prompt(new TextPrompt<int>("[green]Enter spot number to edit:[/]").Validate(n => n > 0 ? ValidationResult.Success() : ValidationResult.Error("[red]Invalid number[/]")));
                var spot = GetSpot(area, number); if (spot == null) { UI.TypewriterWrite("Spot not found in specified area."); UI.WaitForKey(); return; }

                var newArea = AnsiConsole.Prompt(new TextPrompt<string>($"[green]New area (current: {spot.Area}) - leave empty to keep:[/]").AllowEmpty());
                var newType = AnsiConsole.Prompt(new TextPrompt<string>($"[green]New type (current: {spot.Type}) - leave empty to keep:[/]").AllowEmpty());

                if (!string.IsNullOrWhiteSpace(newType))
                {
                    if (!AreasByType.ContainsKey(newType)) { UI.TypewriterWrite($"Type '{newType}' is not recognized."); return; }
                    spot.Type = newType;
                }

                if (!string.IsNullOrWhiteSpace(newArea) && !newArea.Equals(spot.Area, StringComparison.OrdinalIgnoreCase))
                {
                    if (!spotsByArea.TryGetValue(newArea, out var newList)) { newList = new List<ParkingSpot>(); spotsByArea[newArea] = newList; }
                    if (newList.Any(s => s.Number == spot.Number)) { UI.TypewriterWrite($"A spot with number {spot.Number} already exists in area {newArea}."); return; }
                    spotsByArea[spot.Area].Remove(spot);
                    spot.Area = newArea;
                    newList.Add(spot);
                    if (!spotsByArea[area].Any()) spotsByArea.Remove(area);
                }

                UI.TypewriterWrite("Spot updated.");
                SaveToFile();
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); UI.WaitForKey(); }
        }

        public void DeleteSpot()
        {
            try
            {
                var area = AnsiConsole.Prompt(new TextPrompt<string>("[green]Enter area of spot to delete:[/]").AllowEmpty());
                var number = AnsiConsole.Prompt(new TextPrompt<int>("[green]Enter spot number to delete:[/]").Validate(n => n > 0 ? ValidationResult.Success() : ValidationResult.Error("[red]Invalid number[/]")));
                var spot = GetSpot(area, number); if (spot == null) { UI.TypewriterWrite("Spot not found in specified area."); UI.WaitForKey(); return; }
                if (spot.IsReserved && spot.ReservationEnd > DateTime.Now) { UI.TypewriterWrite("Cannot delete a spot that is currently reserved."); return; }
                spotsByArea[area].Remove(spot);
                if (!spotsByArea[area].Any()) spotsByArea.Remove(area);
                UI.TypewriterWrite("Spot deleted.");
                SaveToFile();
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); UI.WaitForKey(); }
        }

        // Interactive map UI which accepts the current user — role-aware actions (reserve/release)
        public void ShowMapUI(User user)
        {
            try
            {
                var type = SelectType();
                if (type == null) return;

                var area = SelectAreaForType(type);
                if (area == null) return;

                if (!spotsByArea.TryGetValue(area, out var list) ||
                    !list.Any(s => s.Type.Equals(type, StringComparison.OrdinalIgnoreCase)))
                {
                    UI.TypewriterWrite("No spots defined for the selected type/area.");
                    return;
                }

                var spotsForMap = list
                    .Where(s => s.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(s => s.Number)
                    .ToList();

                var highlight = spotsForMap
                    .FirstOrDefault(s => s.ReservedBy.Equals(user.Username, StringComparison.OrdinalIgnoreCase))
                    ?.Number;

                // Only two modes now: Table + Sixel
                var viewMode = AnsiConsole.Prompt(new SelectionPrompt<string>()
                    .Title("[green]View mode[/]")
                    .AddChoices(new[] { "Table", "Map" }));

                // SIXEL MODE (kept as you requested)
                if (viewMode == "Map")
                {
                    var rendered = SixelRenderer.TryRender(spotsForMap, area, type);
                    if (rendered)
                    {
                        UI.TypewriterWrite("Displayed sixel image. Press any key to continue...");
                        UI.WaitForKey();
                    }
                    else
                    {
                        UI.TypewriterWrite("No sixel map found for this area/type. Showing table instead.");
                        UI.WaitForKey();
                    }
                }

                // ALWAYS show the table after sixel or direct table mode
                UI.RenderParkingMapTable(spotsForMap, area, type, columns: 4, highlightSpot: highlight);

                // Handle user actions (unchanged)
                while (true)
                {
                    var action = AnsiConsole.Prompt(
                        new TextPrompt<string>("[green]Select action ([[R]]/[[L]]/[[V]]/[[Q]] to quit map):[/]")
                        .Validate(s => !string.IsNullOrWhiteSpace(s)
                            ? ValidationResult.Success()
                            : ValidationResult.Error("[red]Enter a choice[/]")));

                    var act = action.Trim().ToUpperInvariant();

                    if (act == "Q") break;

                    if (act == "R") TryReserveFromMap(user, area, type, spotsForMap);
                    else if (act == "L") TryReleaseFromMap(user, area, type, spotsForMap);
                    else if (act == "V") ViewSpotDetails(spotsForMap);
                    else UI.TypewriterWrite("Unknown action.");

                    // Refresh
                    spotsForMap = spotsByArea.TryGetValue(area, out var refreshed)
                        ? refreshed.Where(s => s.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
                                   .OrderBy(s => s.Number)
                                   .ToList()
                        : new List<ParkingSpot>();

                    var newHighlight = spotsForMap
                        .FirstOrDefault(s => s.ReservedBy.Equals(user.Username, StringComparison.OrdinalIgnoreCase))
                        ?.Number;

                    UI.RenderParkingMapTable(spotsForMap, area, type, columns: 4, highlightSpot: newHighlight);
                }
            }
            catch (Exception ex)
            {
                UI.TypewriterWrite($"Error: {ex.Message}");
                UI.WaitForKey();
            }
        }

        private void TryReserveFromMap(User user, string area, string type, List<ParkingSpot> spots)
        {
            try
            {
                var available = spots.Where(s => !s.IsReserved).OrderBy(s => s.Number).ToList();
                if (!available.Any()) { UI.TypewriterWrite("No available spots."); return; }

                var choiceList = available.Select(s => $"{s.Number}").ToList();
                var chosen = AnsiConsole.Prompt(new SelectionPrompt<string>().Title("[green]Select spot to reserve[/]").AddChoices(choiceList));
                if (!int.TryParse(chosen, out int num)) return;

                var spot = GetSpot(area, num);
                if (spot == null || spot.IsReserved) { UI.TypewriterWrite("Spot not available."); return; }

                var mins = AnsiConsole.Prompt(new TextPrompt<int>("[green]Duration in minutes:[/]").Validate(n => n > 0 ? ValidationResult.Success() : ValidationResult.Error("[red]Enter a positive number[/]")));
                string reserver;
                if (user is ParkingManagerUser || user is Admin)
                {
                    reserver = AnsiConsole.Prompt(new TextPrompt<string>("[green]Enter name to reserve for (leave empty for your username):[/]").AllowEmpty());
                    if (string.IsNullOrWhiteSpace(reserver)) reserver = user.Username;
                }
                else reserver = user.Username;

                spot.IsReserved = true;
                spot.ReservedBy = reserver;
                spot.ReservationEnd = DateTime.Now.AddMinutes(mins);
                SaveToFile();
                UI.TypewriterWrite($"Spot {spot.Number} in {area} reserved by {reserver} until {spot.ReservationEnd}");
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); UI.WaitForKey(); }
        }

        private void TryReleaseFromMap(User user, string area, string type, List<ParkingSpot> spots)
        {
            try
            {
                var reservedInArea = spots.Where(s => s.IsReserved).ToList();
                if (!reservedInArea.Any()) { UI.TypewriterWrite("No reserved spots to release."); return; }

                var choiceList = reservedInArea.Select(s => $"{s.Number} (by {s.ReservedBy})").ToList();
                var chosen = AnsiConsole.Prompt(new SelectionPrompt<string>().Title("[green]Select spot to release[/]").AddChoices(choiceList));
                var numberToken = chosen.Split(' ')[0];
                if (!int.TryParse(numberToken, out int num)) return;

                var spot = GetSpot(area, num);
                if (spot == null) { UI.TypewriterWrite("Spot not found."); UI.WaitForKey(); return; }

                if (user is StudentOrEmployee)
                {
                    if (!string.Equals(spot.ReservedBy, user.Username, StringComparison.OrdinalIgnoreCase))
                    {
                        UI.TypewriterWrite("You can only release your own reservation.");
                        UI.WaitForKey();
                        return;
                    }
                }

                var confirm = AnsiConsole.Confirm($"Confirm release of spot {spot.Number} (reserved by {spot.ReservedBy})?");
                if (!confirm) { UI.TypewriterWrite("Release cancelled."); return; }

                spot.IsReserved = false; spot.ReservedBy = string.Empty; spot.ReservationEnd = null;
                SaveToFile();
                UI.TypewriterWrite($"Spot {spot.Number} in {area} released.");
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); UI.WaitForKey(); }
        }

        private void ViewSpotDetails(List<ParkingSpot> spots)
        {
            try
            {
                var choices = spots.Select(s => $"{s.Number}").ToList();
                var chosen = AnsiConsole.Prompt(new SelectionPrompt<string>().Title("[green]Select spot to view[/]").AddChoices(choices));
                if (!int.TryParse(chosen, out int num)) return;

                var spot = spots.FirstOrDefault(s => s.Number == num);
                if (spot == null) { UI.TypewriterWrite("Spot not found."); UI.WaitForKey(); return; }

                var details = new Markup($"[bold {UIColor()}]Spot {spot.Number}[/]\n[green]Area:[/] {spot.Area}\n[green]Type:[/] {spot.Type}\n[green]Status:[/] {(spot.IsReserved ? $"Reserved by {spot.ReservedBy}" : "Available")}\n[green]Reservation end:[/] {(spot.ReservationEnd?.ToString() ?? "-")}");
                AnsiConsole.Write(new Panel(details) { Border = BoxBorder.Rounded, BorderStyle = new Style(foreground: Spectre.Console.Color.Green) });
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); UI.WaitForKey(); }
        }

        public void ReserveSpot(User caller)
        {
            try
            {
                var type = SelectType(); if (type == null) return;
                var area = SelectAreaForType(type); if (area == null) return;
                if (!spotsByArea.TryGetValue(area, out var list)) { UI.TypewriterWrite("No spots available for selected area."); return; }

                var available = list.Where(s => !s.IsReserved && s.Type.Equals(type, StringComparison.OrdinalIgnoreCase)).OrderBy(s => s.Number).ToList();
                if (!available.Any()) { UI.TypewriterWrite("No spots available for the selected type/area."); return; }

                var chosen = AnsiConsole.Prompt(new SelectionPrompt<int>().Title("[green]Select spot to reserve[/]").AddChoices(available.Select(s => s.Number)));
                var spot = GetSpot(area, chosen);
                if (spot == null || spot.IsReserved) { UI.TypewriterWrite("Spot not available."); return; }

                var mins = AnsiConsole.Prompt(new TextPrompt<int>("[green]Duration in minutes:[/]").Validate(n => n > 0 ? ValidationResult.Success() : ValidationResult.Error("[red]Enter a positive number[/]")));
                string reserver;
                if (caller is ParkingManagerUser || caller is Admin)
                {
                    reserver = AnsiConsole.Prompt(new TextPrompt<string>("[green]Enter name to reserve for (leave empty = self):[/]").AllowEmpty());
                    if (string.IsNullOrWhiteSpace(reserver)) reserver = caller.Username;
                }
                else reserver = caller.Username;

                spot.IsReserved = true; spot.ReservedBy = reserver; spot.ReservationEnd = DateTime.Now.AddMinutes(mins);
                SaveToFile();
                UI.TypewriterWrite($"Spot {spot.Number} in {area} reserved by {reserver} until {spot.ReservationEnd}");
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); }
        }

        public void ReleaseSpot(string username)
        {
            try
            {
                var spot = AllSpots().FirstOrDefault(s => s.ReservedBy == username);
                if (spot == null)
                {
                    // Only allow Admins and ParkingManagers to release arbitrary spots
                    var userRole = AppState.Users?.ListUsers()
                        .FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase)).Role;

                    if (string.Equals(userRole, "Admin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(userRole, "ParkingManager", StringComparison.OrdinalIgnoreCase))
                    {
                        var confirm = AnsiConsole.Confirm("Do you want to release a specific spot?");
                        if (!confirm) return;
                        var area = AnsiConsole.Prompt(new TextPrompt<string>("[green]Enter area of spot to release:[/]").AllowEmpty());
                        var number = AnsiConsole.Prompt(new TextPrompt<int>("[green]Enter spot number to release:[/]").Validate(n => n > 0 ? ValidationResult.Success() : ValidationResult.Error("[red]Invalid number[/]")));
                        spot = GetSpot(area, number);
                        if (spot == null) { UI.TypewriterWrite("Spot not found."); UI.WaitForKey(); return; }
                    }
                    else
                    {
                        UI.TypewriterWrite("No active reservation found under your name.");
                        UI.WaitForKey();
                        return;
                    }
                }

                spot.IsReserved = false; spot.ReservedBy = string.Empty; spot.ReservationEnd = null;
                SaveToFile();
                UI.TypewriterWrite($"Spot {spot.Number} in {spot.Area} released.");
            }
            catch (Exception ex) { UI.TypewriterWrite($"Error: {ex.Message}"); }
        }

        public void ShowMyReservation(string username)
        {
            var spot = AllSpots().FirstOrDefault(s => string.Equals(s.ReservedBy, username, StringComparison.OrdinalIgnoreCase));
            if (spot == null) { UI.TypewriterWrite("You have no active reservation."); UI.WaitForKey(); return; }

            // Show map for the spot's area and highlight
            if (spotsByArea.TryGetValue(spot.Area, out var areaList))
            {
                var spotsForMap = areaList.Where(s => s.Type.Equals(spot.Type, StringComparison.OrdinalIgnoreCase)).OrderBy(s => s.Number).ToList();
                UI.RenderParkingMapTable(spotsForMap, spot.Area, spot.Type, columns: 4, highlightSpot: spot.Number);
            }

            UI.TypewriterWrite(spot.ToString());
        }

        public void AutoReleaseExpiredSpots()
        {
            bool changed = false;
            var expired = AllSpots().Where(s => s.IsReserved && s.ReservationEnd <= DateTime.Now).ToList();
            foreach (var s in expired)
            {
                s.IsReserved = false;
                s.ReservedBy = string.Empty;
                s.ReservationEnd = null;
                changed = true;
            }
            if (changed) SaveToFile();
        }

        private void SaveToFile()
        {
            try
            {
                var lines = new List<string>();
                lines.Add("Number,Area,Type,IsReserved,ReservedBy,ReservationEnd");
                lines.AddRange(AllSpots().Select(s => s.ToCsv()));
                FileHelper.WriteAllLinesAtomic(FilePath, lines);
                Logger.LogInfo($"Saved {lines.Count - 1} parking spots to {FilePath}");
            }
            catch (Exception ex)
            {
                UI.TypewriterWrite($"Save error: {ex.Message}");
                UI.WaitForKey();
                Logger.LogError($"SaveToFile error: {ex.Message}");
            }
        }

        private void LoadFromFile()
        {
            try
            {
                var existing = FileHelper.ReadAllLinesSafe(FilePath);
                if (existing == null || existing.Length == 0)
                {
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Motorcycle", Area = "ALLIED" }, false);
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Motorcycle", Area = "NGE" }, false);
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Motorcycle", Area = "Tres de Abril" }, false);
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Car", Area = "RTL" }, false);
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Car", Area = "GLE" }, false);
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Car", Area = "ESPACIO" }, false);
                    AddDefaultSpot(new ParkingSpot { Number = 1, Type = "Car", Area = "Tres de Abril (C)" }, false);
                    SaveToFile();
                }
                else
                {
                    // skip header if present
                    var lines = existing.ToList();
                    if (lines.Count > 0 && lines[0].StartsWith("Number", StringComparison.OrdinalIgnoreCase)) lines = lines.Skip(1).ToList();
                    var loaded = lines.Select(ParkingSpot.FromCsv);
                    spotsByArea.Clear();
                    foreach (var s in loaded) AddDefaultSpot(s, false);
                    Logger.LogInfo($"Loaded {spotsByArea.Values.Sum(l => l.Count)} parking spots from {FilePath}");
                }
            }
            catch (Exception ex)
            {
                UI.TypewriterWrite($"Load error: {ex.Message}");
                UI.WaitForKey();
                Logger.LogError($"LoadFromFile error: {ex.Message}");
            }
        }

        private void AddDefaultSpot(ParkingSpot spot, bool saveAfter = true)
        {
            if (!spotsByArea.TryGetValue(spot.Area, out var list)) { list = new List<ParkingSpot>(); spotsByArea[spot.Area] = list; }
            if (!list.Any(s => s.Number == spot.Number)) list.Add(spot);
            if (saveAfter) SaveToFile();
        }

        private static string UIColor() => "springgreen1";
    }

    // ------------------ USERS MANAGER ------------------
    class UsersManager
    {
        private readonly string FilePath = FileHelper.GetDataPath("users.csv");
        private readonly List<UserRecord> users = new();

        public UsersManager() => LoadFromFile();

        public IEnumerable<(string Username, string Role)> ListUsers() => users.Select(u => (u.Username, u.Role));

        public bool DeleteUser(string username, out string message)
        {
            var u = users.FirstOrDefault(x => string.Equals(x.Username, username, StringComparison.OrdinalIgnoreCase));
            if (u == null) { message = "User not found."; return false; }
            // prevent deleting the last admin user
            if (string.Equals(u.Role, "Admin", StringComparison.OrdinalIgnoreCase))
            {
                var totalAdmins = users.Count(x => string.Equals(x.Role, "Admin", StringComparison.OrdinalIgnoreCase));
                if (totalAdmins <= 1) { message = "Cannot delete the last admin account."; return false; }
            }
            users.Remove(u);
            SaveToFile();
            Logger.LogInfo($"User deleted: {username}");
            message = "User deleted."; return true;
        }

        public bool AddUser(string username, string role, string password, out string message)
        {
            username = (username ?? string.Empty).Trim();
            role = (role ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(username)) { message = "Username cannot be empty."; return false; }
            if (users.Any(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase))) { message = "Username already exists."; return false; }
            var salt = CreateSalt();
            var hash = HashPasswordWithSalt(password ?? string.Empty, salt);
            users.Add(new UserRecord { Username = username, Role = role, Salt = Convert.ToHexString(salt), PasswordHash = hash });
            SaveToFile();
            Logger.LogInfo($"User created: {username} (role={role})");
            message = "User created."; return true;
        }

        public (bool ok, string? role) ValidateCredentials(string username, string password)
        {
            var u = users.FirstOrDefault(x => string.Equals(x.Username, username, StringComparison.OrdinalIgnoreCase));
            if (u == null) return (false, null);
            // if user has a salt, use PBKDF2; otherwise, fall back to legacy SHA256
            if (!string.IsNullOrEmpty(u.Salt))
            {
                var salt = Convert.FromHexString(u.Salt);
                var h = HashPasswordWithSalt(password ?? string.Empty, salt);
                return (h == u.PasswordHash, u.Role);
            }
            else
            {
                var h = HashPassword(password ?? string.Empty);
                return (h == u.PasswordHash, u.Role);
            }
        }

        private static string HashPassword(string password)
        {
            using var sha = SHA256.Create();
            var bs = Encoding.UTF8.GetBytes(password ?? string.Empty);
            var hash = sha.ComputeHash(bs);
            return Convert.ToHexString(hash);
        }

        private static byte[] CreateSalt()
        {
            var salt = new byte[16];
            RandomNumberGenerator.Fill(salt);
            return salt;
        }

        private static string HashPasswordWithSalt(string password, byte[] salt)
        {
            // PBKDF2 with SHA256
            using var r = new Rfc2898DeriveBytes(password ?? string.Empty, salt, 100_000, HashAlgorithmName.SHA256);
            var key = r.GetBytes(32);
            return Convert.ToHexString(key);
        }

        private void SaveToFile()
        {
            try
            {
                var lines = new List<string>
        {
            "Username,Role,Salt,PasswordHash"
        };
                lines.AddRange(users.Select(u => $"{u.Username},{u.Role},{u.Salt},{u.PasswordHash}"));
                FileHelper.WriteAllLinesAtomic(FilePath, lines);
                Logger.LogInfo($"Saved {users.Count} users to {FilePath}");
            }
            catch { }
        }

        private void LoadFromFile()
        {
            try
            {
                FileHelper.EnsureFileExists(FilePath);
                var loaded = FileHelper.ReadAllLinesSafe(FilePath);
                users.Clear();
                foreach (var l in loaded)
                {
                    var p = l.Split(',');
                    if (p.Length >= 4)
                    {
                        users.Add(new UserRecord { Username = p[0], Role = p[1], Salt = p[2], PasswordHash = p[3] });
                    }
                    else if (p.Length == 3)
                    {
                        // legacy file format: username,role,passwordHash (no salt)
                        users.Add(new UserRecord { Username = p[0], Role = p[1], Salt = "", PasswordHash = p[2] });
                    }
                }
                Logger.LogInfo($"Loaded {users.Count} users from {FilePath}");
            }
            catch { }
        }

        private record UserRecord { public string Username { get; init; } = ""; public string Role { get; init; } = ""; public string Salt { get; init; } = ""; public string PasswordHash { get; init; } = ""; }
    }

    // ------------------ PROGRAM ENTRY POINT ------------------
    class Program
    {
        static void Main()
        {
            // make sure Spectre uses a consistent color scheme (we pick green-heavy style implicitly by using markup)
            var manager = new ParkingManager();
            var users = new UsersManager();

            // expose to AppState so Admin.ManageUsers can access it
            AppState.Users = users;

            while (true)
            {
                manager.AutoReleaseExpiredSpots();
                UI.RenderHeader("LOGIN");

                UI.TypewriterWrite("[1] Admin");
                UI.TypewriterWrite("[2] Parking Manager");
                UI.TypewriterWrite("[3] Student/Employee");
                UI.TypewriterWrite("[4] Create Account");
                UI.TypewriterWrite("[5] Exit");

                var choice = UI.Prompt("Select:")?.Trim();
                User? user = null;

                switch (choice)
                {
                    case "1":
                        {
                            var aUser = UI.Prompt("Admin Username:");
                            var aPass = UI.PromptSecret("Password:");
                            if (Admin.ValidatePassword(aPass))
                                user = new Admin(string.IsNullOrWhiteSpace(aUser) ? "admin" : aUser);
                            else { UI.TypewriterWrite("Invalid password."); UI.WaitForKey(); continue; }
                            break;
                        }
                    case "2":
                        {
                            var mUser = UI.Prompt("Manager Username:");
                            var mPass = UI.PromptSecret("Password:");
                            if (ParkingManagerUser.ValidatePassword(mPass))
                                user = new ParkingManagerUser(string.IsNullOrWhiteSpace(mUser) ? "manager" : mUser);
                            else { UI.TypewriterWrite("Invalid password."); UI.WaitForKey(); continue; }
                            break;
                        }
                    case "3":
                        {
                            // Require username/password and validate against stored users
                            var uName = UI.Prompt("Username:");
                            var pwd = UI.PromptSecret("Password:");
                            var (ok, role) = users.ValidateCredentials(uName ?? string.Empty, pwd ?? string.Empty);
                            if (!ok)
                            {
                                UI.TypewriterWrite("Invalid username or password.");
                                UI.WaitForKey();
                                continue;
                            }

                            if (string.Equals(role, "StudentOrEmployee", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(role))
                            {
                                user = new StudentOrEmployee(string.IsNullOrWhiteSpace(uName) ? "user" : uName);
                            }
                            else if (string.Equals(role, "ParkingManager", StringComparison.OrdinalIgnoreCase))
                            {
                                user = new ParkingManagerUser(string.IsNullOrWhiteSpace(uName) ? "manager" : uName);
                            }
                            else if (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase))
                            {
                                // For safety, do not auto-accept admin from users file — require admin password
                                var aPass = UI.PromptSecret("Admin password:");
                                if (Admin.ValidatePassword(aPass)) user = new Admin(string.IsNullOrWhiteSpace(uName) ? "admin" : uName);
                                else { UI.TypewriterWrite("Invalid admin password."); UI.WaitForKey(); continue; }
                            }
                            break;
                        }
                    case "4":
                        {
                            UI.RenderHeader("CREATE ACCOUNT");
                            var newUser = UI.Prompt("New username:").Trim();
                            var newPass = UI.PromptSecret("Password:");
                            var newPass2 = UI.PromptSecret("Confirm password:");
                            if (newPass != newPass2) { UI.TypewriterWrite("Passwords do not match."); UI.WaitForKey(); continue; }
                            if (string.IsNullOrWhiteSpace(newUser)) { UI.TypewriterWrite("Invalid username."); UI.WaitForKey(); continue; }
                            if (users.AddUser(newUser, "StudentOrEmployee", newPass, out var msg))
                            {
                                UI.TypewriterWrite(msg);
                                user = new StudentOrEmployee(newUser);
                            }
                            else { UI.TypewriterWrite(msg); continue; }
                            break;
                        }
                    case "5":
                        {
                            UI.TypewriterWrite("Goodbye!");
                            return;
                        }
                    default:
                        UI.TypewriterWrite("Invalid choice.");
                        continue;
                }

                if (user != null) user.ShowMenu(manager);
            }
        }
    }
}
