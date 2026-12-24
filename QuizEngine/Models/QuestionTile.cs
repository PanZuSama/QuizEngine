// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using QuizEngine.Models.Formats;
using QuizEngine.Models.QuestionKinds;
using QuizEngine.Services;

namespace QuizEngine.Models
{
    public enum TileState
    {
        Open,       // Spielbar
        Active,     // Gerade geöffnet
        Played      // Ausgegraut (abgeschlossen)
    }

    public class QuestionTile : INotifyPropertyChanged
    {
        private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".m4v"
        };

        private string _id = Guid.NewGuid().ToString();
        private int _points = 100;
        private int _penaltyOnWrong;

        // 1. Frage-Media (Audio oder Video – per ShowQuestionVideoVisual auch mit Bild im Stream!)
        private string _audioFilePath = string.Empty;
        private double _cueStartSeconds;
        private double _cueEndSeconds;
        private double _cueDurationSeconds;
        private float _audioVolume = 0.85f;
        private bool _showQuestionVideoVisual;
        private bool _muteQuestionVideo;

        // 2. Auflösungs-Media (Video ODER längeres Audio + Lösungstext)
        private string _revealVideoFilePath = string.Empty;
        private double _revealStartSeconds;
        private double _revealEndSeconds;
        private float _revealVideoVolume = 0.85f;

        // 3. Text- & Bilder-Quiz Felder (für Klassisches Quiz, Bilder-Quiz & Show-Mix)
        private string _questionPromptText = string.Empty;
        private string _questionImagePath = string.Empty;
        private string _revealImagePath = string.Empty;
        private bool _blurQuestionImage;
        private double _imageBlurRadius;
        private double _imageZoom = 1.0;
        private double _imageOffsetX;
        private double _imageOffsetY;

        // 4. Multiple-Choice, Fragetyp-Plugins (E2) & Antwort-Timer
        private QuestionKind _kind = QuestionKind.Standard;
        private bool _isMultipleChoice;
        private string _optionA = string.Empty;
        private string _optionB = string.Empty;
        private string _optionC = string.Empty;
        private string _optionD = string.Empty;
        private int _correctOptionIndex;
        private double _estimationTargetValue;
        private string _estimationUnit = string.Empty;
        private string _orderingItemsRaw = string.Empty;
        private string _hotSeatNotes = string.Empty;
        private int _answerTimerSeconds;
        private bool _hasCustomPoints;

        private string _answerTitle = string.Empty;
        private string _answerSubtitle = string.Empty;
        private bool _isSpecialQuestion;
        private bool _isDoublePoints;
        private bool _isRiskQuestion;
        private bool _isAllTeamsBuzzer;
        private bool _isOneShotAudio;
        private string _specialQuestionNote = string.Empty;
        private TileState _state = TileState.Open;

        public string Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        public int Points
        {
            get => _points;
            set
            {
                _points = Math.Max(0, value);
                if (_isSpecialQuestion && _isRiskQuestion && _penaltyOnWrong != _points)
                {
                    _penaltyOnWrong = _points;
                    OnPropertyChanged(nameof(PenaltyOnWrong));
                    OnPropertyChanged(nameof(HasPenalty));
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectivePoints));
                OnPropertyChanged(nameof(EffectivePenalty));
            }
        }

        public int PenaltyOnWrong
        {
            get => _penaltyOnWrong;
            set
            {
                _penaltyOnWrong = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasPenalty));
                OnPropertyChanged(nameof(EffectivePenalty));
            }
        }

        // ===== FRAGE-MEDIA (AUDIO ODER VIDEO) =====
        public string AudioFilePath
        {
            get => _audioFilePath;
            set
            {
                _audioFilePath = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAudio));
                OnPropertyChanged(nameof(IsAudioSourceVideo));
                OnPropertyChanged(nameof(IsQuestionVideoActive));
                OnPropertyChanged(nameof(IsQuestionAudioOnly));
                OnPropertyChanged(nameof(QuestionMediaHeaderLabel));
                OnPropertyChanged(nameof(AudioFileName));
                OnPropertyChanged(nameof(TrimSummary));
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public bool ShowQuestionVideoVisual
        {
            get => _showQuestionVideoVisual;
            set
            {
                if (_showQuestionVideoVisual == value) return;
                _showQuestionVideoVisual = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsQuestionVideoActive));
                OnPropertyChanged(nameof(IsQuestionAudioOnly));
                OnPropertyChanged(nameof(QuestionMediaHeaderLabel));
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public bool MuteQuestionVideo
        {
            get => _muteQuestionVideo;
            set
            {
                if (_muteQuestionVideo == value) return;
                _muteQuestionVideo = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(QuestionMediaHeaderLabel));
            }
        }

        public double CueStartSeconds
        {
            get => _cueStartSeconds;
            set
            {
                _cueStartSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveCueDurationSeconds));
                OnPropertyChanged(nameof(HasTrimRange));
                OnPropertyChanged(nameof(TrimSummary));
            }
        }

        public double CueEndSeconds
        {
            get => _cueEndSeconds;
            set
            {
                _cueEndSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveCueDurationSeconds));
                OnPropertyChanged(nameof(HasTrimRange));
                OnPropertyChanged(nameof(TrimSummary));
            }
        }

        public double CueDurationSeconds
        {
            get => _cueDurationSeconds;
            set
            {
                _cueDurationSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveCueDurationSeconds));
                OnPropertyChanged(nameof(HasTrimRange));
                OnPropertyChanged(nameof(TrimSummary));
            }
        }

        public float AudioVolume
        {
            get => _audioVolume;
            set
            {
                _audioVolume = Math.Clamp(value, 0f, 1f);
                OnPropertyChanged();
                OnPropertyChanged(nameof(AudioVolumePercent));
            }
        }

        [JsonIgnore]
        public int AudioVolumePercent => (int)Math.Round(AudioVolume * 100f);

        // ===== AUFLÖSUNGS-MEDIA (VIDEO ODER AUDIO) =====
        public string RevealVideoFilePath
        {
            get => _revealVideoFilePath;
            set
            {
                _revealVideoFilePath = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasRevealVideo));
                OnPropertyChanged(nameof(IsRevealMediaVideo));
                OnPropertyChanged(nameof(IsRevealMediaAudio));
                OnPropertyChanged(nameof(RevealMediaHeaderLabel));
                OnPropertyChanged(nameof(RevealVideoFileName));
                OnPropertyChanged(nameof(RevealTrimSummary));
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public double RevealStartSeconds
        {
            get => _revealStartSeconds;
            set
            {
                _revealStartSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveRevealDurationSeconds));
                OnPropertyChanged(nameof(RevealTrimSummary));
            }
        }

        public double RevealEndSeconds
        {
            get => _revealEndSeconds;
            set
            {
                _revealEndSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveRevealDurationSeconds));
                OnPropertyChanged(nameof(RevealTrimSummary));
            }
        }

        public float RevealVideoVolume
        {
            get => _revealVideoVolume;
            set
            {
                _revealVideoVolume = Math.Clamp(value, 0f, 1f);
                OnPropertyChanged();
                OnPropertyChanged(nameof(RevealVideoVolumePercent));
            }
        }

        [JsonIgnore]
        public int RevealVideoVolumePercent => (int)Math.Round(RevealVideoVolume * 100f);

        // ===== TEXT- & BILDER-QUIZ FELDER =====
        public string QuestionPromptText
        {
            get => _questionPromptText;
            set
            {
                _questionPromptText = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasQuestionPrompt));
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public string QuestionImagePath
        {
            get => _questionImagePath;
            set
            {
                _questionImagePath = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasQuestionImage));
                OnPropertyChanged(nameof(QuestionImageFileName));
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public string RevealImagePath
        {
            get => _revealImagePath;
            set
            {
                _revealImagePath = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasRevealImage));
                OnPropertyChanged(nameof(RevealImageFileName));
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public bool BlurQuestionImage
        {
            get => _blurQuestionImage;
            set
            {
                _blurQuestionImage = value;
                if (value && _imageBlurRadius < 1.0)
                {
                    _imageBlurRadius = 20.0;
                    OnPropertyChanged(nameof(ImageBlurRadius));
                }
                else if (!value && _imageBlurRadius > 0.0)
                {
                    _imageBlurRadius = 0.0;
                    OnPropertyChanged(nameof(ImageBlurRadius));
                }
                OnPropertyChanged();
            }
        }

        public double ImageBlurRadius
        {
            get => _imageBlurRadius;
            set
            {
                _imageBlurRadius = Math.Clamp(value, 0.0, 45.0);
                bool shouldBlur = _imageBlurRadius > 0.5;
                if (_blurQuestionImage != shouldBlur)
                {
                    _blurQuestionImage = shouldBlur;
                    OnPropertyChanged(nameof(BlurQuestionImage));
                }
                OnPropertyChanged();
            }
        }

        public double ImageZoom
        {
            get => _imageZoom;
            set
            {
                _imageZoom = Math.Clamp(value, 1.0, 3.5);
                OnPropertyChanged();
                OnPropertyChanged(nameof(ImageZoomPercent));
            }
        }

        [JsonIgnore]
        public int ImageZoomPercent => (int)Math.Round(ImageZoom * 100.0);

        public double ImageOffsetX
        {
            get => _imageOffsetX;
            set { _imageOffsetX = Math.Clamp(value, -1.0, 1.0); OnPropertyChanged(); }
        }

        public double ImageOffsetY
        {
            get => _imageOffsetY;
            set { _imageOffsetY = Math.Clamp(value, -1.0, 1.0); OnPropertyChanged(); }
        }

        public void ResetImageAdjustments()
        {
            ImageBlurRadius = 0;
            ImageZoom = 1.0;
            ImageOffsetX = 0;
            ImageOffsetY = 0;
        }

        // ===== FRAGETYP-PLUGIN (E2), MULTIPLE CHOICE & TIMER =====
        public QuestionKind Kind
        {
            get => _kind;
            set
            {
                if (_kind == value) return;
                _kind = value;
                bool shouldBeMc = value == QuestionKind.MultipleChoice;
                if (_isMultipleChoice != shouldBeMc)
                {
                    _isMultipleChoice = shouldBeMc;
                    OnPropertyChanged(nameof(IsMultipleChoice));
                    OnPropertyChanged(nameof(HasMultipleChoiceOptions));
                }
                OnPropertyChanged();
                NotifyQuestionKindChanged();
            }
        }

        public double EstimationTargetValue
        {
            get => _estimationTargetValue;
            set
            {
                if (Math.Abs(_estimationTargetValue - value) < 0.00001) return;
                _estimationTargetValue = value;
                OnPropertyChanged();
                NotifyQuestionKindChanged();
            }
        }

        public string EstimationUnit
        {
            get => _estimationUnit;
            set
            {
                _estimationUnit = value ?? string.Empty;
                OnPropertyChanged();
                NotifyQuestionKindChanged();
            }
        }

        public string OrderingItemsRaw
        {
            get => _orderingItemsRaw;
            set
            {
                _orderingItemsRaw = value ?? string.Empty;
                OnPropertyChanged();
                NotifyQuestionKindChanged();
            }
        }

        public string HotSeatNotes
        {
            get => _hotSeatNotes;
            set
            {
                _hotSeatNotes = value ?? string.Empty;
                OnPropertyChanged();
                NotifyQuestionKindChanged();
            }
        }

        [JsonIgnore] public bool IsEstimationQuestion => Kind == QuestionKind.Estimation;
        [JsonIgnore] public bool IsOrderingQuestion => Kind == QuestionKind.Ordering;
        [JsonIgnore] public bool IsHotSeatQuestion => Kind == QuestionKind.HotSeat;
        [JsonIgnore] public string QuestionKindBadge => QuestionKindRegistry.Get(Kind).BadgeText;
        [JsonIgnore] public bool HasQuestionKindBadge => !string.IsNullOrWhiteSpace(QuestionKindBadge);
        [JsonIgnore] public string QuestionKindStreamInstruction => QuestionKindRegistry.Get(Kind).BuildStreamInstruction(this);
        [JsonIgnore] public string QuestionKindSolutionSummary => QuestionKindRegistry.Get(Kind).FormatSolutionSummary(this);

        public bool IsMultipleChoice
        {
            get => _isMultipleChoice;
            set
            {
                if (_isMultipleChoice == value) return;
                _isMultipleChoice = value;
                if (value && _kind != QuestionKind.MultipleChoice)
                {
                    _kind = QuestionKind.MultipleChoice;
                    OnPropertyChanged(nameof(Kind));
                    NotifyQuestionKindChanged();
                }
                else if (!value && _kind == QuestionKind.MultipleChoice)
                {
                    _kind = QuestionKind.Standard;
                    OnPropertyChanged(nameof(Kind));
                    NotifyQuestionKindChanged();
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasMultipleChoiceOptions));
            }
        }

        public string OptionA { get => _optionA; set { _optionA = value ?? string.Empty; OnPropertyChanged(); OnPropertyChanged(nameof(HasMultipleChoiceOptions)); } }
        public string OptionB { get => _optionB; set { _optionB = value ?? string.Empty; OnPropertyChanged(); OnPropertyChanged(nameof(HasMultipleChoiceOptions)); } }
        public string OptionC { get => _optionC; set { _optionC = value ?? string.Empty; OnPropertyChanged(); OnPropertyChanged(nameof(HasMultipleChoiceOptions)); } }
        public string OptionD { get => _optionD; set { _optionD = value ?? string.Empty; OnPropertyChanged(); OnPropertyChanged(nameof(HasMultipleChoiceOptions)); } }

        public int CorrectOptionIndex
        {
            get => _correctOptionIndex;
            set { _correctOptionIndex = Math.Clamp(value, 0, 3); OnPropertyChanged(); OnPropertyChanged(nameof(CorrectOptionLetter)); }
        }

        [JsonIgnore]
        public string CorrectOptionLetter => CorrectOptionIndex switch { 0 => "A", 1 => "B", 2 => "C", 3 => "D", _ => "A" };

        [JsonIgnore]
        public bool HasMultipleChoiceOptions =>
            IsMultipleChoice && (!string.IsNullOrWhiteSpace(OptionA) || !string.IsNullOrWhiteSpace(OptionB)
                              || !string.IsNullOrWhiteSpace(OptionC) || !string.IsNullOrWhiteSpace(OptionD));

        public int AnswerTimerSeconds
        {
            get => _answerTimerSeconds;
            set { _answerTimerSeconds = Math.Clamp(value, 0, 300); OnPropertyChanged(); }
        }

        public bool HasCustomPoints
        {
            get => _hasCustomPoints;
            set { _hasCustomPoints = value; OnPropertyChanged(); }
        }

        public (bool IsReady, string TooltipText) EvaluateReadiness(QuizFormat format) =>
            QuizFormatRegistry.Get(format).EvaluateTileReadiness(this);

        private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif"
        };

        public static bool IsImageExtension(string? filePath) =>
            !string.IsNullOrWhiteSpace(filePath) && ImageExtensions.Contains(Path.GetExtension(filePath));

        [JsonIgnore] public bool HasQuestionPrompt => !string.IsNullOrWhiteSpace(QuestionPromptText);
        [JsonIgnore] public bool HasQuestionImage => !string.IsNullOrWhiteSpace(QuestionImagePath);
        [JsonIgnore] public bool HasRevealImage => !string.IsNullOrWhiteSpace(RevealImagePath);
        [JsonIgnore] public string QuestionImageFileName => HasQuestionImage ? Path.GetFileName(QuestionImagePath) : LocalizationService.T("Kein Frage-Bild", "No question image");
        [JsonIgnore] public string RevealImageFileName => HasRevealImage ? Path.GetFileName(RevealImagePath) : LocalizationService.T("Kein Auflösungs-Bild", "No reveal image");
        [JsonIgnore] public bool HasAnyQuestionContent => HasAudio || HasQuestionImage || HasQuestionPrompt;
        [JsonIgnore] public bool HasAnyRevealMedia => HasRevealVideo || HasRevealImage;

        public string AnswerTitle
        {
            get => _answerTitle;
            set
            {
                _answerTitle = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MediaReadinessTooltip));
            }
        }

        public string AnswerSubtitle
        {
            get => _answerSubtitle;
            set { _answerSubtitle = value ?? string.Empty; OnPropertyChanged(); }
        }

        // Setzt alle Inhalte einer Kachel auf leer zurück (Punktwert & Bonus-Regel bleiben erhalten)
        public void ClearContent()
        {
            AudioFilePath = string.Empty;
            CueStartSeconds = 0;
            CueEndSeconds = 0;
            CueDurationSeconds = 0;
            AudioVolume = 0.85f;
            ShowQuestionVideoVisual = false;
            MuteQuestionVideo = false;
            RevealVideoFilePath = string.Empty;
            RevealStartSeconds = 0;
            RevealEndSeconds = 0;
            RevealVideoVolume = 0.85f;
            QuestionPromptText = string.Empty;
            QuestionImagePath = string.Empty;
            RevealImagePath = string.Empty;
            ResetImageAdjustments();
            IsMultipleChoice = false;
            Kind = QuestionKind.Standard;
            EstimationTargetValue = 0;
            EstimationUnit = string.Empty;
            OrderingItemsRaw = string.Empty;
            HotSeatNotes = string.Empty;
            OptionA = string.Empty;
            OptionB = string.Empty;
            OptionC = string.Empty;
            OptionD = string.Empty;
            CorrectOptionIndex = 0;
            AnswerTimerSeconds = 0;
            AnswerTitle = string.Empty;
            AnswerSubtitle = string.Empty;
            IsSpecialQuestion = false;
            IsDoublePoints = false;
            IsRiskQuestion = false;
            IsAllTeamsBuzzer = false;
            IsOneShotAudio = false;
            SpecialQuestionNote = string.Empty;
        }

        // Tauscht den gesamten Fragen- & Medien-Inhalt zwischen zwei Kacheln (Punktwerte/Position bleiben je Kachel erhalten)
        public static void SwapContent(QuestionTile a, QuestionTile b)
        {
            if (ReferenceEquals(a, b)) return;

            (a.AudioFilePath, b.AudioFilePath) = (b.AudioFilePath, a.AudioFilePath);
            (a.CueStartSeconds, b.CueStartSeconds) = (b.CueStartSeconds, a.CueStartSeconds);
            (a.CueEndSeconds, b.CueEndSeconds) = (b.CueEndSeconds, a.CueEndSeconds);
            (a.CueDurationSeconds, b.CueDurationSeconds) = (b.CueDurationSeconds, a.CueDurationSeconds);
            (a.AudioVolume, b.AudioVolume) = (b.AudioVolume, a.AudioVolume);
            (a.ShowQuestionVideoVisual, b.ShowQuestionVideoVisual) = (b.ShowQuestionVideoVisual, a.ShowQuestionVideoVisual);
            (a.MuteQuestionVideo, b.MuteQuestionVideo) = (b.MuteQuestionVideo, a.MuteQuestionVideo);

            (a.RevealVideoFilePath, b.RevealVideoFilePath) = (b.RevealVideoFilePath, a.RevealVideoFilePath);
            (a.RevealStartSeconds, b.RevealStartSeconds) = (b.RevealStartSeconds, a.RevealStartSeconds);
            (a.RevealEndSeconds, b.RevealEndSeconds) = (b.RevealEndSeconds, a.RevealEndSeconds);
            (a.RevealVideoVolume, b.RevealVideoVolume) = (b.RevealVideoVolume, a.RevealVideoVolume);

            (a.QuestionPromptText, b.QuestionPromptText) = (b.QuestionPromptText, a.QuestionPromptText);
            (a.QuestionImagePath, b.QuestionImagePath) = (b.QuestionImagePath, a.QuestionImagePath);
            (a.RevealImagePath, b.RevealImagePath) = (b.RevealImagePath, a.RevealImagePath);
            (a.ImageBlurRadius, b.ImageBlurRadius) = (b.ImageBlurRadius, a.ImageBlurRadius);
            (a.ImageZoom, b.ImageZoom) = (b.ImageZoom, a.ImageZoom);
            (a.ImageOffsetX, b.ImageOffsetX) = (b.ImageOffsetX, a.ImageOffsetX);
            (a.ImageOffsetY, b.ImageOffsetY) = (b.ImageOffsetY, a.ImageOffsetY);

            var aKind = a.Kind;
            var bKind = b.Kind;
            a.Kind = bKind;
            b.Kind = aKind;
            (a.EstimationTargetValue, b.EstimationTargetValue) = (b.EstimationTargetValue, a.EstimationTargetValue);
            (a.EstimationUnit, b.EstimationUnit) = (b.EstimationUnit, a.EstimationUnit);
            (a.OrderingItemsRaw, b.OrderingItemsRaw) = (b.OrderingItemsRaw, a.OrderingItemsRaw);
            (a.HotSeatNotes, b.HotSeatNotes) = (b.HotSeatNotes, a.HotSeatNotes);
            (a.OptionA, b.OptionA) = (b.OptionA, a.OptionA);
            (a.OptionB, b.OptionB) = (b.OptionB, a.OptionB);
            (a.OptionC, b.OptionC) = (b.OptionC, a.OptionC);
            (a.OptionD, b.OptionD) = (b.OptionD, a.OptionD);
            (a.CorrectOptionIndex, b.CorrectOptionIndex) = (b.CorrectOptionIndex, a.CorrectOptionIndex);
            (a.AnswerTimerSeconds, b.AnswerTimerSeconds) = (b.AnswerTimerSeconds, a.AnswerTimerSeconds);

            (a.AnswerTitle, b.AnswerTitle) = (b.AnswerTitle, a.AnswerTitle);
            (a.AnswerSubtitle, b.AnswerSubtitle) = (b.AnswerSubtitle, a.AnswerSubtitle);

            bool aSpec = a.IsSpecialQuestion, bSpec = b.IsSpecialQuestion;
            bool aDbl = a.IsDoublePoints, bDbl = b.IsDoublePoints;
            bool aRisk = a.IsRiskQuestion, bRisk = b.IsRiskQuestion;
            bool aBuzz = a.IsAllTeamsBuzzer, bBuzz = b.IsAllTeamsBuzzer;
            bool aOne = a.IsOneShotAudio, bOne = b.IsOneShotAudio;
            string aNote = a.SpecialQuestionNote, bNote = b.SpecialQuestionNote;

            a.IsDoublePoints = bDbl; a.IsRiskQuestion = bRisk; a.IsAllTeamsBuzzer = bBuzz; a.IsOneShotAudio = bOne; a.SpecialQuestionNote = bNote; a.IsSpecialQuestion = bSpec;
            b.IsDoublePoints = aDbl; b.IsRiskQuestion = aRisk; b.IsAllTeamsBuzzer = aBuzz; b.IsOneShotAudio = aOne; b.SpecialQuestionNote = aNote; b.IsSpecialQuestion = aSpec;
        }

        // Kopiert alle Inhalte aus einer Quell-Kachel (behält Ziel-ID, Punkte, Status & Position bei)
        public void CopyContentFrom(QuestionTile source)
        {
            if (source == null || ReferenceEquals(this, source)) return;

            AudioFilePath = source.AudioFilePath;
            CueStartSeconds = source.CueStartSeconds;
            CueEndSeconds = source.CueEndSeconds;
            CueDurationSeconds = source.CueDurationSeconds;
            AudioVolume = source.AudioVolume;
            ShowQuestionVideoVisual = source.ShowQuestionVideoVisual;
            MuteQuestionVideo = source.MuteQuestionVideo;

            RevealVideoFilePath = source.RevealVideoFilePath;
            RevealStartSeconds = source.RevealStartSeconds;
            RevealEndSeconds = source.RevealEndSeconds;
            RevealVideoVolume = source.RevealVideoVolume;

            QuestionPromptText = source.QuestionPromptText;
            QuestionImagePath = source.QuestionImagePath;
            RevealImagePath = source.RevealImagePath;
            ImageBlurRadius = source.ImageBlurRadius;
            ImageZoom = source.ImageZoom;
            ImageOffsetX = source.ImageOffsetX;
            ImageOffsetY = source.ImageOffsetY;

            Kind = source.Kind;
            EstimationTargetValue = source.EstimationTargetValue;
            EstimationUnit = source.EstimationUnit;
            OrderingItemsRaw = source.OrderingItemsRaw;
            HotSeatNotes = source.HotSeatNotes;
            OptionA = source.OptionA;
            OptionB = source.OptionB;
            OptionC = source.OptionC;
            OptionD = source.OptionD;
            CorrectOptionIndex = source.CorrectOptionIndex;
            AnswerTimerSeconds = source.AnswerTimerSeconds;

            AnswerTitle = source.AnswerTitle;
            AnswerSubtitle = source.AnswerSubtitle;

            IsDoublePoints = source.IsDoublePoints;
            IsRiskQuestion = source.IsRiskQuestion;
            IsAllTeamsBuzzer = source.IsAllTeamsBuzzer;
            IsOneShotAudio = source.IsOneShotAudio;
            SpecialQuestionNote = source.SpecialQuestionNote;
            IsSpecialQuestion = source.IsSpecialQuestion;
        }

        // ===== SONDERFRAGE-OPTIONEN =====
        public bool IsSpecialQuestion
        {
            get => _isSpecialQuestion;
            set
            {
                if (_isSpecialQuestion == value) return;
                _isSpecialQuestion = value;
                OnPropertyChanged();
                NotifySpecialSummaryChanged();
            }
        }

        public bool IsDoublePoints
        {
            get => _isDoublePoints;
            set
            {
                if (_isDoublePoints == value) return;
                _isDoublePoints = value;
                if (value && !_isSpecialQuestion) IsSpecialQuestion = true;
                OnPropertyChanged();
                NotifySpecialSummaryChanged();
            }
        }

        public bool IsRiskQuestion
        {
            get => _isRiskQuestion;
            set
            {
                if (_isRiskQuestion == value) return;
                _isRiskQuestion = value;
                if (value && !_isSpecialQuestion) IsSpecialQuestion = true;
                OnPropertyChanged();
                NotifySpecialSummaryChanged();
            }
        }

        public bool IsAllTeamsBuzzer
        {
            get => _isAllTeamsBuzzer;
            set
            {
                if (_isAllTeamsBuzzer == value) return;
                _isAllTeamsBuzzer = value;
                if (value && !_isSpecialQuestion) IsSpecialQuestion = true;
                OnPropertyChanged();
                NotifySpecialSummaryChanged();
            }
        }

        public bool IsOneShotAudio
        {
            get => _isOneShotAudio;
            set
            {
                if (_isOneShotAudio == value) return;
                _isOneShotAudio = value;
                if (value && !_isSpecialQuestion) IsSpecialQuestion = true;
                OnPropertyChanged();
                NotifySpecialSummaryChanged();
            }
        }

        public string SpecialQuestionNote
        {
            get => _specialQuestionNote;
            set
            {
                _specialQuestionNote = value ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(_specialQuestionNote) && !_isSpecialQuestion)
                {
                    IsSpecialQuestion = true;
                }
                OnPropertyChanged();
                NotifySpecialSummaryChanged();
            }
        }

        [JsonIgnore]
        public TileState State
        {
            get => _state;
            set { _state = value; OnPropertyChanged(); }
        }

        [JsonIgnore]
        public bool HasPenalty => EffectivePenalty > 0;

        [JsonIgnore]
        public int EffectivePoints => (IsSpecialQuestion && IsDoublePoints) ? Points * 2 : Points;

        [JsonIgnore]
        public string EffectivePointsBadge => LocalizationService.T($"{EffectivePoints} Pkt", $"{EffectivePoints} pts");

        [JsonIgnore]
        public int EffectivePenalty
        {
            get
            {
                int basePen = PenaltyOnWrong;
                if (basePen <= 0) return 0;
                return (IsSpecialQuestion && IsDoublePoints) ? basePen * 2 : basePen;
            }
        }

        [JsonIgnore]
        public string SpecialSummary
        {
            get
            {
                if (!IsSpecialQuestion) return string.Empty;
                var tags = new List<string>();
                if (IsDoublePoints) tags.Add(LocalizationService.T("×2 Punkte", "×2 Points"));
                if (IsRiskQuestion) tags.Add(LocalizationService.T("Risiko-Minus", "Risk Penalty"));
                if (IsAllTeamsBuzzer) tags.Add(LocalizationService.T("Alle Teams / Buzzer", "All Teams / Buzzer"));
                if (IsOneShotAudio) tags.Add(LocalizationService.T("Nur 1× Hören", "Listen 1× Only"));
                if (!string.IsNullOrWhiteSpace(SpecialQuestionNote)) tags.Add(SpecialQuestionNote.Trim());
                return tags.Count > 0 ? string.Join(" · ", tags) : LocalizationService.T("Sonderfrage", "Special Question");
            }
        }

        [JsonIgnore]
        public bool HasAudio => !string.IsNullOrWhiteSpace(AudioFilePath);

        [JsonIgnore]
        public bool HasRevealVideo => !string.IsNullOrWhiteSpace(RevealVideoFilePath);

        [JsonIgnore]
        public bool IsAudioSourceVideo => IsVideoExtension(AudioFilePath);

        [JsonIgnore]
        public bool IsQuestionVideoActive => HasAudio && IsAudioSourceVideo && ShowQuestionVideoVisual;

        [JsonIgnore]
        public bool IsQuestionAudioOnly => HasAudio && !IsQuestionVideoActive;

        [JsonIgnore]
        public bool IsRevealMediaVideo => HasRevealVideo && IsVideoExtension(RevealVideoFilePath);

        [JsonIgnore]
        public bool IsRevealMediaAudio => HasRevealVideo && !IsVideoExtension(RevealVideoFilePath);

        [JsonIgnore]
        public string QuestionMediaHeaderLabel => IsQuestionVideoActive
            ? (MuteQuestionVideo
                ? LocalizationService.T("🎬 FRAGE-VIDEO (STUMM IM STREAM)", "🎬 QUESTION VIDEO (MUTED ON STREAM)")
                : LocalizationService.T("🎬 FRAGE-VIDEO (BILD + TON)", "🎬 QUESTION VIDEO (PICTURE + AUDIO)"))
            : LocalizationService.T("🎵 FRAGE-MEDIA (AUDIO ODER VIDEO)", "🎵 QUESTION MEDIA (AUDIO OR VIDEO)");

        [JsonIgnore]
        public string RevealMediaHeaderLabel => IsRevealMediaAudio
            ? LocalizationService.T("🎵 AUFLÖSUNGS-AUDIO (LÄNGERER CLIP + TEXT)", "🎵 REVEAL AUDIO (LONGER CLIP + TEXT)")
            : (IsRevealMediaVideo
                ? LocalizationService.T("🎬 AUFLÖSUNGS-VIDEO (BILD + TON)", "🎬 REVEAL VIDEO (PICTURE + AUDIO)")
                : LocalizationService.T("🎬 / 🎵 AUFLÖSUNGS-MEDIA (VIDEO ODER AUDIO)", "🎬 / 🎵 REVEAL MEDIA (VIDEO OR AUDIO)"));

        public static bool IsVideoExtension(string? filePath) =>
            !string.IsNullOrWhiteSpace(filePath) && VideoExtensions.Contains(Path.GetExtension(filePath));

        [JsonIgnore]
        public double EffectiveCueDurationSeconds =>
            CueEndSeconds > CueStartSeconds
                ? CueEndSeconds - CueStartSeconds
                : CueDurationSeconds;

        [JsonIgnore]
        public double EffectiveRevealDurationSeconds =>
            RevealEndSeconds > RevealStartSeconds
                ? RevealEndSeconds - RevealStartSeconds
                : 0;

        [JsonIgnore]
        public bool HasTrimRange =>
            CueStartSeconds > 0.01 || CueEndSeconds > 0.01 || CueDurationSeconds > 0.01;

        [JsonIgnore]
        public string TrimSummary => FormatTrimSummary(HasAudio, CueStartSeconds, CueEndSeconds, CueDurationSeconds);

        [JsonIgnore]
        public string RevealTrimSummary => FormatTrimSummary(HasRevealVideo, RevealStartSeconds, RevealEndSeconds, 0);

        [JsonIgnore]
        public string AudioFileName =>
            string.IsNullOrWhiteSpace(AudioFilePath)
                ? LocalizationService.T("Kein Frage-Audio / -Video", "No question audio / video")
                : Path.GetFileName(AudioFilePath);

        [JsonIgnore]
        public string RevealVideoFileName =>
            string.IsNullOrWhiteSpace(RevealVideoFilePath)
                ? LocalizationService.T("Kein Auflösungs-Media (nur Text)", "No reveal media (text only)")
                : Path.GetFileName(RevealVideoFilePath);

        [JsonIgnore]
        public string MediaReadinessTooltip =>
            $"{(IsQuestionVideoActive ? LocalizationService.T("🎬 Frage-Video", "🎬 Question Video") : LocalizationService.T("🎵 Frage-Audio", "🎵 Question Audio"))}: {AudioFileName}\n" +
            $"{(IsRevealMediaAudio ? LocalizationService.T("🎵 Auflösungs-Audio", "🎵 Reveal Audio") : LocalizationService.T("🎬 Auflösungs-Media", "🎬 Reveal Media"))}: {RevealVideoFileName}\n" +
            $"{LocalizationService.T("🖼️ Frage-Bild", "🖼️ Question Image")}: {QuestionImageFileName}\n" +
            $"{LocalizationService.T("❓ Fragetext", "❓ Question Text")}: {(HasQuestionPrompt ? LocalizationService.T("Vorhanden", "Present") : LocalizationService.T("Leer", "Empty"))}";

        private static string FormatTrimSummary(bool hasFile, double start, double end, double fallbackDuration)
        {
            if (!hasFile) return LocalizationService.T("Keine Datei zugewiesen", "No file assigned");
            if (end > start)
            {
                double len = end - start;
                return $"✂ {FormatTime(start)} → {FormatTime(end)} ({len:0.0}s)";
            }
            if (start > 0.01 && fallbackDuration > 0.01)
            {
                double computedEnd = start + fallbackDuration;
                return $"✂ {FormatTime(start)} → {FormatTime(computedEnd)} ({fallbackDuration:0.0}s)";
            }
            if (start > 0.01)
            {
                return LocalizationService.T($"✂ Ab {FormatTime(start)} → Ende", $"✂ From {FormatTime(start)} → End");
            }
            if (fallbackDuration > 0.01)
            {
                return $"✂ 00:00.0 → {FormatTime(fallbackDuration)} ({fallbackDuration:0.0}s)";
            }
            return LocalizationService.T("Volle Länge (ungeschnitten)", "Full length (untrimmed)");
        }

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(EffectivePointsBadge));
            OnPropertyChanged(nameof(SpecialSummary));
            OnPropertyChanged(nameof(MediaReadinessTooltip));
            OnPropertyChanged(nameof(QuestionMediaHeaderLabel));
            OnPropertyChanged(nameof(RevealMediaHeaderLabel));
            OnPropertyChanged(nameof(AudioFileName));
            OnPropertyChanged(nameof(RevealVideoFileName));
            OnPropertyChanged(nameof(QuestionImageFileName));
            OnPropertyChanged(nameof(RevealImageFileName));
            OnPropertyChanged(nameof(TrimSummary));
            OnPropertyChanged(nameof(RevealTrimSummary));
            NotifyQuestionKindChanged();
        }

        private static string FormatTime(double seconds)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 100}";
        }

        private void NotifyQuestionKindChanged()
        {
            OnPropertyChanged(nameof(IsEstimationQuestion));
            OnPropertyChanged(nameof(IsOrderingQuestion));
            OnPropertyChanged(nameof(IsHotSeatQuestion));
            OnPropertyChanged(nameof(QuestionKindBadge));
            OnPropertyChanged(nameof(HasQuestionKindBadge));
            OnPropertyChanged(nameof(QuestionKindStreamInstruction));
            OnPropertyChanged(nameof(QuestionKindSolutionSummary));
        }

        private void NotifySpecialSummaryChanged()
        {
            OnPropertyChanged(nameof(SpecialSummary));
            OnPropertyChanged(nameof(EffectivePoints));
            OnPropertyChanged(nameof(EffectivePenalty));
            OnPropertyChanged(nameof(HasPenalty));
        }

        private bool _isEditorFilteredOut;

        [JsonIgnore]
        public bool IsEditorFilteredOut
        {
            get => _isEditorFilteredOut;
            set
            {
                if (_isEditorFilteredOut == value) return;
                _isEditorFilteredOut = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EditorTileOpacity));
            }
        }

        [JsonIgnore]
        public double EditorTileOpacity => _isEditorFilteredOut ? 0.24 : 1.0;

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
