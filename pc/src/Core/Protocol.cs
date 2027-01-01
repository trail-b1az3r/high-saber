// What the HighSaber server answers, as the Quest mod reads it (quest/include/core/client.hpp, quest/src/core/client.cpp).
// Pure C#: no game types, so these readers are tested in pc/test/CoreTests.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace HighSaber.PC.Server {
    /// How a clan stands beside a name. The colour is always "#rrggbb"
    public class ClanTag { public string Tag = "", Color = "#B0A8D6"; }

    /// What a map asks for: the icon's name in the assets without "type_", its kind and its meaning
    public class Sign { public string Icon = "", Kind = "", Name = ""; }

    public class Stars {
        public double Value, Pass, Acc, Tech;
        /// tech, speed, acc or stamina. Empty on servers that don't say it
        public string Type = "";
        /// The type first, then what else is special about the map
        public List<Sign> Signs = new List<Sign>();
        /// Those the numbers are for, such as SF,DA. Empty for the map as it is
        public string Modifiers = "";
    }

    /// How the player stood before a posted score and after it. Country ranks are 0 without a country
    public class Change {
        public double PpBefore, Pp;
        public int RankBefore, Rank, CountryRankBefore, CountryRank;
        public string Country = "";
    }

    /// Until an event is over, a run of it is only on the event's leaderboard. Rank: among the event's runs of the map, 0 when an earlier one of the player is better.
    /// Beats: it replaces the player's best when the event ends
    public class EventResult { public string Name = ""; public int Rank; public bool Beats; }

    /// One line of what a play did: the number now, and how much it moved. Way: 1 better, -1 worse, 0 the same
    public class Gain { public string Now = "", By = ""; public int Way; }

    public class Score {
        public long Id, PlayerId, SetAt, Picture;
        public string Player = "", Modifiers = "", Headset = "", State = "", Ending = "";
        public int Rank, BaseScore, Misses, BadCuts, Bombs, Walls, Pauses, MaxCombo, PausePenalty;
        public double Accuracy, Pp, PassPp, AccPp, TechPp, StaminaPp, ReadingPp;
        /// How much of the map was played, up to 1
        public double Reached = 1;
        public bool Failed, FullCombo;
        public List<ClanTag> Clans = new List<ClanTag>();
        /// The hash, mode and difficulty it was played on, together
        public string Map = "";
        /// Only in the answer to a posted score
        public Change Change;
        public EventResult Event;
    }

    /// The clan with the most pp on a map
    public class Captor { public string Name = ""; public ClanTag Tag = new ClanTag(); public double Pp; }

    /// Which runs a leaderboard shows, as the server calls them. Kind: "", nomods, nopause, scpm or event. Scope: "", friends or clan
    public class BoardFilter { public string Kind = "", Scope = ""; }

    public class Board {
        /// ranked, rated (stars without pp), unranked, unrated, pending or unrequested
        public string State = "";
        public Stars Stars = new Stars();
        /// The same with the modifiers that were asked for
        public Stars Played = new Stars();
        /// open, approved or declined. Empty when nobody asked for this map to be ranked
        public string Request = "";
        public bool Requested;
        /// When a declined map can be asked for again. 0 for any other
        public long RequestAgain;
        /// The player got to the end of it without No Fail's help. Servers before 0.1.27 don't say
        public bool Passed = true;
        public int Total, Page = 1, PageSize = 10;
        public List<Score> Scores = new List<Score>();
        public Score Mine;
        public Captor Captor;
        /// The name of the event this map is in. Empty when there is none that is on or about to begin
        public string Event = "";
        /// How much more pp a modifier gives on this map: 0.35 is 35% more
        public List<KeyValuePair<string, double>> Modifiers = new List<KeyValuePair<string, double>>();
    }

    public class Skill { public double Pp, Share; }

    public class Player {
        public long Id;
        public string Name = "";
        public double Pp;
        public int Rank;
        public long Picture;
    }

    public class Profile : Player {
        /// accuracy, pass, stamina, reading, tech
        public Skill[] Skills = new Skill[5];
        public int Prestige, Level = 1, Into, Needed;
        public Profile() { for (int i = 0; i < Skills.Length; i++) Skills[i] = new Skill(); }
    }

    public class Mistake { public double Time; public string Kind = ""; }

    /// What one hand did in a run
    public class HandStats {
        /// Average points before the cut, for the centre and after it
        public double[] Cut = new double[3];
        public double Before, After, TimeDependence, Timing;
        public int Misses, BadCuts, Bombs;
    }

    public class RunStats {
        public HandStats Left = new HandStats(), Right = new HandStats();
        /// Average cut for each place, from the bottom left. 0 where no notes were
        public double[] Grid = new double[12];
        public int Streak;
        public double FcAccuracy, JumpDistance, Height, PausedSeconds;
        public double[] Head = new double[3];
    }

    /// What the server read from the replay of a score
    public class PlayedRun {
        public bool Replay;
        /// The accuracy so far, for every second
        public List<double> Graph = new List<double>();
        public List<Mistake> Mistakes = new List<Mistake>();
        /// The average score of a hand's cuts, out of 115. 0 without any
        public double Left, Right;
        /// Only with a replay
        public RunStats Stats;
        /// pp without mistakes, and what modifiers added: 0.35 is 35%
        public double FcPp, Bonus;
        public int Watched;
        public List<ClanTag> Clans = new List<ClanTag>();
        /// Whether the player of this headset follows them. Null for their own runs
        public bool? IsFriend;
    }

    public class Finding { public string Title = "", Detail = "", Advice = ""; public double? Time; }
    public class Coaching { public string Advice = ""; public List<Finding> Findings = new List<Finding>(); }

    /// An event or a post in the news. Times are unix seconds, 0 for none
    public class NewsItem {
        /// The event's name in addresses. Empty for a post
        public string Id = "", Title = "", Text = "";
        public long At, Starts, Ends;
        public int Maps, Number;
        /// The address of the picture somebody chose for a post. Empty for its shape
        public string Picture = "";
        public bool IsEvent => Id.Length > 0;
    }

    /// pp by accuracy for one map and modifiers, in even steps from 0% to 100%
    public class PpCurve {
        public string State = "";
        public List<double> Pp = new List<double>();
        /// With the modifiers. Null on servers before 0.1.32
        public Stars Rating;

        public double At(double accuracy) {
            if (Pp.Count == 0) return 0;
            double at = Math.Max(0, Math.Min(1, accuracy)) * (Pp.Count - 1);
            int below = (int)at;
            return below + 1 < Pp.Count ? Pp[below] + (Pp[below + 1] - Pp[below]) * (at - below) : Pp[Pp.Count - 1];
        }
    }

    public class ModUpdate { public string Version = "", File = ""; public long Size; }

    /// Whether a finished run beats the player's best on its map. All: the server keeps every run of this player whole
    public class Worth { public bool Send = true, All; public double Pp, Accuracy; }

    public class LinkCode { public string Code = "", Poll = ""; }
    public class LinkState { public bool Linked; public string Token = "", Name = ""; }

    /// Turns the server's JSON into the models above. Missing or wrongly typed fields give 0, "" or null, never an exception.
    public static class Protocol {
        public static readonly string[] SkillKeys = { "acc", "pass", "stamina", "reading", "tech" };

        public static JToken Child(JToken o, string name) => o is JObject obj ? obj[name] : null;

        public static string Text(JToken o, string name) => Child(o, name) is JValue v && v.Type == JTokenType.String ? (string)v.Value : "";

        public static double Number(JToken o, string name) => Dbl(Child(o, name));

        public static int Int(JToken o, string name) => (int)Math.Max(-2e9, Math.Min(2e9, Number(o, name)));

        public static long Long(JToken o, string name) {
            var t = Child(o, name);
            if (!IsNumber(t)) return 0;
            var value = ((JValue)t).Value;
            return value is long l ? l : value is int i ? i : value is double d && d > -9.2e18 && d < 9.2e18 ? (long)d : 0;
        }

        public static bool Flag(JToken o, string name) => Child(o, name) is JValue v && v.Type == JTokenType.Boolean && (bool)v.Value;

        private static bool IsNumber(JToken t) => t is JValue v && (v.Type == JTokenType.Float || v.Type == JTokenType.Integer);

        /// Any JSON number as a double; anything else, or a number too large for it, is 0
        public static double Dbl(JToken t) {
            if (!IsNumber(t)) return 0;
            switch (((JValue)t).Value) {
                case double d: return !double.IsNaN(d) && !double.IsInfinity(d) ? d : 0;
                case float f: return !float.IsNaN(f) && !float.IsInfinity(f) ? f : 0;
                case long l: return l;
                case int i: return i;
                case decimal m: return (double)m;
                case System.Numerics.BigInteger big: return (double)big;
                default: return 0;
            }
        }

        public static double[] Numbers(JToken list, int count) {
            var all = new double[count];
            if (list is JArray array)
                for (int i = 0; i < count && i < array.Count; i++) all[i] = Dbl(array[i]);
            return all;
        }

        public static List<ClanTag> ReadClans(JToken list) {
            var clans = new List<ClanTag>();
            if (list is JArray all)
                foreach (var c in all) {
                    var clan = new ClanTag { Tag = Text(c, "tag"), Color = Text(c, "color") };
                    // The colour goes inside a tag, so only a plain #rrggbb is kept
                    bool plain = clan.Color.Length == 7 && clan.Color[0] == '#' && clan.Color.Skip(1).All(Uri.IsHexDigit);
                    if (!plain) clan.Color = "#B0A8D6";
                    if (clan.Tag.Length > 0) clans.Add(clan);
                }
            return clans;
        }

        public static Score ReadScore(JToken v) {
            var reached = Child(v, "reached");
            var change = Child(v, "change") as JObject;
            var held = Child(v, "event") as JObject;
            return new Score {
                Id = Long(v, "id"), PlayerId = Long(v, "playerId"), SetAt = Long(v, "setAt"),
                Player = Text(v, "playerName"), Modifiers = Text(v, "modifiers"), Headset = Text(v, "hmd"), State = Text(v, "state"),
                Rank = Int(v, "rank"), BaseScore = Int(v, "baseScore"),
                Misses = Int(v, "misses"), BadCuts = Int(v, "badCuts"), Bombs = Int(v, "bombs"), Walls = Int(v, "walls"),
                Pauses = Int(v, "pauses"), PausePenalty = Int(v, "pausePenalty"), MaxCombo = Int(v, "maxCombo"),
                Accuracy = Number(v, "accuracy"), Pp = Number(v, "pp"), PassPp = Number(v, "passPp"), AccPp = Number(v, "accPp"), TechPp = Number(v, "techPp"),
                // An older server doesn't send these
                StaminaPp = Number(v, "staminaPp"), ReadingPp = Number(v, "readingPp"),
                Failed = Flag(v, "failed"), FullCombo = Flag(v, "fullCombo"),
                Ending = Text(v, "ending"), Reached = IsNumber(reached) ? Number(v, "reached") : 1,
                Map = Text(v, "hash") + Text(v, "mode") + Text(v, "difficulty"),
                Change = change == null ? null : new Change {
                    PpBefore = Number(change, "ppBefore"), Pp = Number(change, "pp"), RankBefore = Int(change, "rankBefore"), Rank = Int(change, "rank"),
                    CountryRankBefore = Int(change, "countryRankBefore"), CountryRank = Int(change, "countryRank"), Country = Text(change, "country"),
                },
                Event = held == null ? null : new EventResult { Name = Text(held, "name"), Rank = Int(held, "rank"), Beats = Flag(held, "beats") },
            };
        }

        public static Player ReadPlayer(JToken v) => new Player {
            Id = Long(v, "id"), Name = Text(v, "name"), Pp = Number(v, "pp"), Rank = Int(v, "rank"), Picture = Long(Child(v, "look"), "picture"),
        };

        public static Stars ReadRating(JToken rating) => new Stars {
            Value = Number(rating, "stars"), Pass = Number(rating, "pass"), Acc = Number(rating, "acc"), Tech = Number(rating, "tech"),
        };

        public static Board ReadBoard(JToken v) {
            var b = new Board();
            var map = Child(v, "map");
            b.State = Text(map, "state");
            b.Stars = ReadRating(Child(Child(map, "ratings"), "none"));
            b.Stars.Type = Text(map, "type");
            if (Child(map, "signs") is JArray signs)
                foreach (var s in signs) b.Stars.Signs.Add(new Sign { Icon = Text(s, "icon"), Kind = Text(s, "kind"), Name = Text(s, "name") });
            b.Event = Text(Child(v, "event"), "name");
            var request = Child(v, "request");
            b.Request = Text(request, "state");
            b.Requested = Flag(request, "mine");
            b.RequestAgain = Long(request, "until");
            b.Passed = Child(v, "passed") == null || Flag(v, "passed");
            b.Total = Int(v, "total");
            b.Page = Int(v, "page");
            b.PageSize = Math.Max(1, Int(v, "pageSize"));
            if (Child(v, "scores") is JArray scores) foreach (var s in scores) b.Scores.Add(ReadScore(s));
            if (Child(v, "mine") is JObject mine) b.Mine = ReadScore(mine);
            var looks = Child(v, "looks");
            var clans = Child(v, "clans");
            foreach (var s in b.Scores.Concat(b.Mine == null ? Enumerable.Empty<Score>() : new[] { b.Mine })) {
                var id = s.PlayerId.ToString();
                s.Picture = Long(Child(looks, id), "picture");
                s.Clans = ReadClans(Child(clans, id));
            }
            // The first clan of the standing holds the map
            var standing = Child(Child(v, "standing"), "clans");
            if (standing is JArray stand && stand.Count > 0) {
                var tags = ReadClans(stand);
                if (tags.Count > 0) b.Captor = new Captor { Name = Text(stand[0], "name"), Tag = tags[0], Pp = Number(stand[0], "pp") };
            }
            if (Child(map, "modifiers") is JObject worth)
                foreach (var m in worth.Properties())
                    if (IsNumber(m.Value)) b.Modifiers.Add(new KeyValuePair<string, double>(m.Name, Dbl(m.Value)));
            return b;
        }

        public static Board ReadAttempts(JToken v, int page, int count) {
            var b = new Board { Page = page, PageSize = count };
            if (Child(v, "scores") is JArray scores) foreach (var s in scores) b.Scores.Add(ReadScore(s));
            // The server only says whether there are more
            b.Total = (page - 1) * count + b.Scores.Count + (Flag(v, "more") ? 1 : 0);
            return b;
        }

        private static HandStats ReadHand(JToken hits, JToken accuracy, string hand) => new HandStats {
            Cut = Numbers(Child(accuracy, hand + "AverageCut"), 3),
            Before = Number(accuracy, hand + "Preswing"),
            After = Number(accuracy, hand + "Postswing"),
            TimeDependence = Number(accuracy, hand + "TimeDependence"),
            Timing = Number(hits, hand + "Timing"),
            Misses = Int(hits, hand + "Miss"),
            BadCuts = Int(hits, hand + "BadCuts"),
            Bombs = Int(hits, hand + "Bombs"),
        };

        public static PlayedRun ReadRun(JToken v) {
            var run = new PlayedRun { Replay = Flag(v, "replay") };
            if (Child(v, "graph") is JArray graph) foreach (var a in graph) run.Graph.Add(Dbl(a));
            if (Child(v, "mistakes") is JArray list) foreach (var m in list) run.Mistakes.Add(new Mistake { Time = Number(m, "time"), Kind = Text(m, "kind") });
            var accuracy = Child(v, "accuracy");
            if (run.Replay && accuracy is JObject) {
                var hits = Child(v, "hits");
                var win = Child(v, "win");
                var head = Child(win, "averageHeadPosition");
                run.Stats = new RunStats {
                    Left = ReadHand(hits, accuracy, "left"),
                    Right = ReadHand(hits, accuracy, "right"),
                    Grid = Numbers(Child(accuracy, "gridAcc"), 12),
                    Streak = Int(hits, "maxStreak"),
                    FcAccuracy = Number(accuracy, "fcAcc"),
                    JumpDistance = Number(win, "jumpDistance"),
                    Height = Number(win, "averageHeight"),
                    PausedSeconds = Number(win, "totalPauseDuration"),
                    Head = new[] { Number(head, "x"), Number(head, "y"), Number(head, "z") },
                };
            }
            var more = Child(v, "more");
            run.FcPp = Number(more, "fcPp");
            run.Bonus = Number(more, "bonus");
            run.Watched = Int(more, "watched");
            run.Clans = ReadClans(Child(more, "clans"));
            if (Child(more, "friend") is JValue friend && friend.Type == JTokenType.Boolean) run.IsFriend = (bool)friend.Value;
            run.Left = Number(accuracy, "accLeft");
            run.Right = Number(accuracy, "accRight");
            return run;
        }

        public static Profile ReadProfile(JToken v) {
            var p = new Profile {
                Id = ReadPlayer(v).Id, Name = Text(v, "name"), Pp = Number(v, "pp"), Rank = Int(v, "rank"), Picture = Long(Child(v, "look"), "picture"),
            };
            var skills = Child(v, "skills");
            for (int i = 0; i < SkillKeys.Length; i++) {
                var skill = Child(skills, SkillKeys[i]);
                p.Skills[i] = new Skill { Pp = Number(skill, "pp"), Share = Number(skill, "share") };
            }
            var level = Child(v, "level");
            p.Prestige = Int(level, "prestige");
            p.Level = Int(level, "level");
            p.Into = Int(level, "into");
            p.Needed = Int(level, "needed");
            return p;
        }

        public static List<NewsItem> ReadNews(JToken v) {
            var news = new List<NewsItem>();
            if (Child(v, "news") is JArray list)
                foreach (var n in list) {
                    var item = new NewsItem {
                        Id = Text(n, "id"), Title = Text(n, "title"), Text = Text(n, "text"), At = Long(n, "at"), Starts = Long(n, "starts"),
                        Ends = Long(n, "ends"), Maps = Int(n, "maps"), Number = Int(n, "number"), Picture = Text(n, "picture"),
                    };
                    if (item.Title.Length > 0) news.Add(item);
                }
            return news;
        }

        public static Coaching ReadCoaching(JToken v) {
            var c = new Coaching { Advice = Text(v, "advice") };
            if (Child(v, "findings") is JArray list)
                foreach (var f in list) {
                    var time = Child(f, "time");
                    c.Findings.Add(new Finding {
                        Title = Text(f, "title"), Detail = Text(f, "detail"), Advice = Text(f, "advice"),
                        Time = IsNumber(time) ? Dbl(time) : (double?)null,
                    });
                }
            return c;
        }

        public static PpCurve ReadPpCurve(JToken v) {
            var curve = new PpCurve { State = Text(v, "state") };
            if (Child(v, "pp") is JArray list) foreach (var p in list) curve.Pp.Add(Dbl(p));
            var rating = Child(v, "rating");
            if (rating is JObject) curve.Rating = ReadRating(rating);
            return curve;
        }

        public static ModUpdate ReadModUpdate(JToken v) => new ModUpdate { Version = Text(v, "version"), File = Text(v, "file"), Size = Long(v, "size") };

        public static LinkState ReadLink(JToken v) => new LinkState { Linked = Flag(v, "linked"), Token = Text(v, "token"), Name = Text(v, "name") };

        /// The same escaping as the Quest mod: only letters, digits, '-', '_' and '.' stay
        public static string Escape(string part) {
            const string hex = "0123456789ABCDEF";
            var sb = new System.Text.StringBuilder();
            foreach (char c in part ?? "") {
                if (c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) sb.Append(c);
                else foreach (var b in System.Text.Encoding.UTF8.GetBytes(c.ToString())) { sb.Append('%').Append(hex[b >> 4]).Append(hex[b & 15]); }
            }
            return sb.ToString();
        }
    }
}
