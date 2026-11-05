using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The selection panel: click a truck, forklift, door or person in the world to see it on the right with its orders
    /// (a truck to a dock, on hold, first in line, to staging or away; a forklift to charge or back to automatic work; a
    /// door repaired or kept to one direction). Labels as the original HUD words them (ui-model/describe).
    /// </summary>
    public sealed partial class Hud
    {
        VisualElement selPanel, selBody, selActions;
        Label selTitle;
        EntityRef selected;
        float selRefreshAt;

        static readonly Dictionary<TruckStatus, string> TRUCK_STATUS_LABEL = new Dictionary<TruckStatus, string>
        {
            [TruckStatus.scheduled] = "En route", [TruckStatus.delayed] = "Delayed", [TruckStatus.approaching] = "Approaching",
            [TruckStatus.waitingAtGate] = "At gate", [TruckStatus.queued] = "Queued", [TruckStatus.movingToDock] = "Moving to dock",
            [TruckStatus.docking] = "Docking", [TruckStatus.loading] = "Loading", [TruckStatus.unloading] = "Unloading",
            [TruckStatus.waiting] = "Waiting", [TruckStatus.leaving] = "Leaving", [TruckStatus.inTransit] = "In transit",
            [TruckStatus.completed] = "Completed",
        };

        static readonly Dictionary<ForkliftStatus, string> FORKLIFT_STATUS_LABEL = new Dictionary<ForkliftStatus, string>
        {
            [ForkliftStatus.idle] = "Idle", [ForkliftStatus.moving] = "Moving", [ForkliftStatus.pickingUp] = "Picking up",
            [ForkliftStatus.carrying] = "Carrying", [ForkliftStatus.droppingOff] = "Dropping off", [ForkliftStatus.charging] = "Charging",
            [ForkliftStatus.queued] = "Waiting for lane", [ForkliftStatus.blocked] = "Blocked", [ForkliftStatus.broken] = "Broken down",
        };

        void BuildSelection(VisualElement root)
        {
            selPanel = new VisualElement();
            selPanel.style.position = Position.Absolute;
            selPanel.style.right = 12;
            selPanel.style.bottom = 24;
            selPanel.style.width = 360;
            selPanel.style.backgroundColor = Panel;
            Round(selPanel, 8);
            Pad(selPanel, 10, 14);
            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            selTitle = Text("", 16, Ink, true);
            selTitle.style.flexGrow = 1;
            head.Add(selTitle);
            head.Add(SmallButton("×", () => selected = null));
            selPanel.Add(head);
            selBody = new VisualElement();
            selBody.style.marginTop = 4;
            selPanel.Add(selBody);
            selActions = new VisualElement();
            selActions.style.flexDirection = FlexDirection.Row;
            selActions.style.flexWrap = Wrap.Wrap;
            selActions.style.marginTop = 8;
            selPanel.Add(selActions);
            selPanel.style.display = DisplayStyle.None;
            root.Add(selPanel);
        }

        /// <summary>Is the pointer over a piece of the HUD (so a click there is not a click in the world)?</summary>
        bool OverHud(Vector2 screen)
        {
            var panel = doc.rootVisualElement?.panel;
            if (panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            var hit = panel.Pick(p);
            return hit != null && hit != doc.rootVisualElement;
        }

        void PickInWorld()
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            var pos = mouse.position.ReadValue();
            if (OverHud(pos)) return;
            var cam = Camera.main;
            if (cam == null) return;
            var s = runner.Net.Active.state;
            var L = GetLayout(s);
            var at = Picking.PlanPoint(cam.ScreenPointToRay(pos), L);
            if (at == null) return;
            selected = Picking.Pick(s, L, at.Value);
            selRefreshAt = 0;
        }

        Label Line(string text, bool muted = false)
        {
            var l = Text(text, 13, muted ? Muted : Ink);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginTop = 2;
            selBody.Add(l);
            return l;
        }

        void Act(string label, System.Func<CommandResult> run, bool primary = false)
        {
            var b = SmallButton(label, () =>
            {
                var r = run();
                if (r != null && !string.IsNullOrEmpty(r.message)) Toast(r.ok ? r.message : "Not possible", r.ok ? "" : r.message, r.ok ? NotificationSeverity.info : NotificationSeverity.warning);
                selRefreshAt = 0;
            });
            if (primary) b.style.backgroundColor = Blue;
            b.style.marginTop = 4;
            selActions.Add(b);
        }

        void UpdateSelection()
        {
            PickInWorld();
            var s = runner.Net.Active.state;
            if (selected == null)
            {
                selPanel.style.display = DisplayStyle.None;
                return;
            }
            // refreshed a few times a second (rebuilding the buttons each frame would swallow clicks)
            if (Time.unscaledTime < selRefreshAt) return;
            selRefreshAt = Time.unscaledTime + 0.25f;
            selBody.Clear();
            selActions.Clear();
            var cmd = runner.Commands;
            switch (selected.kind)
            {
                case EntityKind.truck:
                {
                    var t = s.trucks[selected.id];
                    if (t == null) { selected = null; return; }
                    var sh = s.shipments[t.shipmentId];
                    selTitle.text = $"{t.id} · {Carriers.Carrier(t.carrierId).name}";
                    Line($"{(t.direction == TruckDirection.inbound ? "Delivery" : "Order")} · {TRUCK_STATUS_LABEL[t.status]}{(string.IsNullOrEmpty(t.note) ? "" : $": {t.note}")}");
                    if (sh != null)
                    {
                        Line($"{sh.id} for {sh.customer} · {Products.FreightWords(sh.lines)}", true);
                        Line($"Due {Format.ClockString(Helpers.LeaveBy(sh))} · {(t.direction == TruckDirection.inbound ? $"{t.cargo.Count} still aboard" : $"{sh.loaded}/{sh.totalPallets} loaded")}", true);
                    }
                    if (!string.IsNullOrEmpty(t.assignedDock) && s.docks[t.assignedDock] != null) Line($"Assigned to {DockName(s.docks[t.assignedDock])}", true);
                    foreach (var d in s.docks.ValuesInPlace)
                    {
                        string id = d.id;
                        Act(DockName(d), () => cmd.AssignDock(t.id, id), d.status == DockStatus.available && string.IsNullOrEmpty(d.truckId));
                    }
                    Act(t.hold ? "Release" : "Hold", () => cmd.HoldTruck(t.id, !t.hold));
                    Act(t.priority ? "Normal priority" : "Prioritise", () => cmd.PrioritizeTruck(t.id));
                    Act("To staging", () => cmd.MoveTruckToStaging(t.id));
                    Act("Send away", () => cmd.DepartTruck(t.id));
                    break;
                }
                case EntityKind.forklift:
                {
                    var f = s.forklifts[selected.id];
                    if (f == null) { selected = null; return; }
                    selTitle.text = $"{f.id} · {f.@operator}";
                    Line($"{(f.status == ForkliftStatus.broken && Maintenance.InService(s, f) ? "In service" : FORKLIFT_STATUS_LABEL[f.status])} · battery {Js.S(JsMath.Round(f.battery))}%");
                    var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
                    if (task != null) Line($"Job: {task.type}{(string.IsNullOrEmpty(task.palletId) ? "" : $" {task.palletId}")}", true);
                    if (!string.IsNullOrEmpty(f.carried)) Line($"Carrying {f.carried}", true);
                    Line($"{f.movesToday} moves today · {Js.S(JsMath.Round(f.distanceToday))} m driven", true);
                    Act("Charge", () => cmd.ForkliftCharge(f.id), true);
                    Act("Automatic work", () => cmd.ForkliftResume(f.id));
                    Act("Service tonight", () => cmd.ForkliftService(f.id, true));
                    break;
                }
                case EntityKind.dock:
                {
                    var d = s.docks[selected.id];
                    if (d == null) { selected = null; return; }
                    selTitle.text = DockName(d);
                    var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                    Line($"{d.status}{(t != null ? $" · {t.id} ({TRUCK_STATUS_LABEL[t.status]})" : "")}");
                    Line($"{(d.conveyor == DockConveyor.fitted ? "Conveyor door: deliveries only" : d.mode == DockMode.any ? "Inbound & outbound" : $"{d.mode} only")} · {d.trucksToday} trucks today · {d.queue.Count} queued", true);
                    if (d.status == DockStatus.offline) Act("Repair", () => cmd.RepairDock(d.id), true);
                    if (d.side == null && d.conveyor == null)
                    {
                        Act("Any", () => cmd.SetDockMode(d.id, DockMode.any));
                        Act("Inbound only", () => cmd.SetDockMode(d.id, DockMode.inbound));
                        Act("Outbound only", () => cmd.SetDockMode(d.id, DockMode.outbound));
                    }
                    break;
                }
                case EntityKind.staff:
                {
                    var m = s.staff[selected.id];
                    if (m == null) { selected = null; return; }
                    selTitle.text = m.name;
                    Line($"{Sim.Config.Staff.ROLE_LABEL[m.role]} · {Sim.Config.Staff.SHIFT_BY_ID[m.shift].label} shift · {Sim.Config.Staff.SkillLabel(Sim.Config.Staff.SkillLevel(m.xp))}");
                    Line(StaffSystem.StaffActivity(s, m), true);
                    Act("Train", () => cmd.TrainStaff(m.id));
                    break;
                }
                default:
                    selected = null;
                    return;
            }
            selPanel.style.display = DisplayStyle.Flex;
        }
    }
}
