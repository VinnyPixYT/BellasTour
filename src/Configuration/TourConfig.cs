using BepInEx.Configuration;

namespace BellasTour.Configuration
{
    internal sealed class TourConfig
    {
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<float> TapRange { get; }

        public ConfigEntry<float> TourSpeed { get; }
        public ConfigEntry<int> MaxStops { get; }
        public ConfigEntry<float> MinStopSpacing { get; }
        public ConfigEntry<float> ArrivalRadius { get; }
        public ConfigEntry<float> MaxTourSeconds { get; }

        public ConfigEntry<string> IntroLine { get; }
        public ConfigEntry<string> OutroLine { get; }
        public ConfigEntry<float> IntroDelay { get; }
        public ConfigEntry<bool> ShowSubtitles { get; }
        public ConfigEntry<int> VoiceBaseFrequency { get; }

        public ConfigEntry<bool> AddRearStep { get; }
        public ConfigEntry<float> SeatOffsetX { get; }
        public ConfigEntry<float> SeatOffsetY { get; }
        public ConfigEntry<float> SeatOffsetZ { get; }

        public TourConfig(ConfigFile file)
        {
            Enabled = file.Bind(
                "General", "Enabled", true,
                "If false, Bella behaves like the unmodded game.");

            TapRange = file.Bind(
                "General", "TapRange", 4.5f,
                new ConfigDescription(
                    "Maximum distance between Bella and the player who tapped/hit her for the tap to start a tour. Standing in front of her never starts a tour.",
                    new AcceptableValueRange<float>(1f, 8f)));

            TourSpeed = file.Bind(
                "Tour", "Speed", 6.5f,
                new ConfigDescription(
                    "Movement speed of the tricycle during the tour.",
                    new AcceptableValueRange<float>(2f, 15f)));

            MaxStops = file.Bind(
                "Tour", "MaxStops", 16,
                new ConfigDescription(
                    "Maximum number of map stops before heading back to where the tour started. Stops are spread across the level.",
                    new AcceptableValueRange<int>(1, 64)));

            MinStopSpacing = file.Bind(
                "Tour", "MinStopSpacing", 5f,
                new ConfigDescription(
                    "Minimum distance between chosen tour stops.",
                    new AcceptableValueRange<float>(1.5f, 25f)));

            ArrivalRadius = file.Bind(
                "Tour", "ArrivalRadius", 1.4f,
                new ConfigDescription(
                    "How close the tricycle must get to a stop before moving on.",
                    new AcceptableValueRange<float>(0.5f, 4f)));

            MaxTourSeconds = file.Bind(
                "Tour", "MaxTourSeconds", 240f,
                new ConfigDescription(
                    "Safety limit for one tour. When reached, Bella finishes the tour and lets the rider off.",
                    new AcceptableValueRange<float>(20f, 900f)));

            IntroLine = file.Bind(
                "Dialogue", "IntroLine", "Want to go explore?",
                "Line Bella says during the close-up before the tour starts.");

            OutroLine = file.Bind(
                "Dialogue", "OutroLine", "Thank you for exploring! Come again.",
                "Line Bella says after the tour ends.");

            IntroDelay = file.Bind(
                "Dialogue", "IntroDelay", 2.4f,
                new ConfigDescription(
                    "Minimum number of seconds the close-up and intro line last before the tricycle starts moving.",
                    new AcceptableValueRange<float>(0.5f, 10f)));

            ShowSubtitles = file.Bind(
                "Dialogue", "ShowSubtitles", true,
                "Show Bella's lines as on-screen subtitles.");

            VoiceBaseFrequency = file.Bind(
                "Dialogue", "VoiceBaseFrequency", 290,
                new ConfigDescription(
                    "Pitch of the synthesized voice. Higher values sound higher and more childlike; lower values sound deeper.",
                    new AcceptableValueRange<int>(80, 500)));

            AddRearStep = file.Bind(
                "Visuals", "AddRearStep", true,
                "Add a small rear footplate for the rider to stand on behind Bella's seat.");

            SeatOffsetX = file.Bind(
                "Visuals", "SeatOffsetX", 0f,
                new ConfigDescription(
                    "Fine tune the rider's standing position left/right on the tricycle.",
                    new AcceptableValueRange<float>(-2f, 2f)));

            SeatOffsetY = file.Bind(
                "Visuals", "SeatOffsetY", 0f,
                new ConfigDescription(
                    "Fine tune the rider's standing position up/down on the tricycle.",
                    new AcceptableValueRange<float>(-2f, 2f)));

            SeatOffsetZ = file.Bind(
                "Visuals", "SeatOffsetZ", 0f,
                new ConfigDescription(
                    "Fine tune the rider's standing position forward/back on the tricycle.",
                    new AcceptableValueRange<float>(-2f, 2f)));
        }
    }
}
