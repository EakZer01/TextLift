namespace TextLift.Models
{
    public class AppSettings
    {
        // Tesseract language code (eng, tha, jpn, kor, chi_sim, fra, deu, ...).
        public string Language { get; set; } = "eng";
        public string HotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string HotkeyKey { get; set; } = "G";
        public bool StartWithWindows { get; set; } = false;
        public bool ShowToast { get; set; } = true;
        public bool RunInTray { get; set; } = true;
        public bool ShowResultWindow { get; set; } = true;
    }
}
