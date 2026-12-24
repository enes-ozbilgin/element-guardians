using EG.AI.BehaviorTree;

namespace EG.AI
{
    /// The AI player's tree (SPEC-v2 §7, SPEC-v3 §4.3), as a teammate or leading. Leaves that run every tick (a potion,
    /// the attack counter, the weapon, aim and trigger), then the first branch that applies, re-checked every tick: dash
    /// through a ring › step out of danger › stand by a fallen partner › on a level, walk it (the leader its own route,
    /// a teammate after its partner) › support a hurt partner › catch up (a teammate) › fight.
    /// Every branch ends its tick: nothing here runs over several ticks.
    public static class AllyTrees
    {
        public static Node<AllyBrain> Build() => new Sequence<AllyBrain>("ally",
            new Always<AllyBrain>("potion", new Sequence<AllyBrain>("drink",
                new Condition<AllyBrain>("low", a => a.ShouldDrink), new Action<AllyBrain>("drink", a => a.Drink()))),
            new Action<AllyBrain>("count attacks", a => a.CountAttack()),
            new Action<AllyBrain>("weapon", a => a.HoldWeapon()),
            new Action<AllyBrain>("aim", a => a.Aim()),
            new Action<AllyBrain>("trigger", a => a.Trigger()),
            new ReactiveSelector<AllyBrain>("act",
                new Sequence<AllyBrain>("ring", new Condition<AllyBrain>("ring arriving", a => a.RingArriving), new Action<AllyBrain>("dash through", a => a.DashThrough())),
                new Sequence<AllyBrain>("flee", new Condition<AllyBrain>("in danger", a => a.InDanger), new Action<AllyBrain>("step out", a => a.StepOut())),
                new Sequence<AllyBrain>("revive", new Condition<AllyBrain>("partner down", a => a.PartnerDown), new Action<AllyBrain>("stand by", a => a.StandBy())),
                new Sequence<AllyBrain>("level",
                    new Condition<AllyBrain>("on a level", a => a.OnLevel),
                    new Action<AllyBrain>("hold fire", a => a.HoldFire()),
                    new Selector<AllyBrain>("walk",
                        new Sequence<AllyBrain>("shop", new Condition<AllyBrain>("at the altar", a => a.ShouldShop), new Action<AllyBrain>("restock", a => a.Restock())),
                        new Sequence<AllyBrain>("lead", new Condition<AllyBrain>("leading", a => a.Leader), new Action<AllyBrain>("route", a => a.Route())),
                        new Condition<AllyBrain>("alone", a => a.Partner == null),
                        new Sequence<AllyBrain>("close", new Condition<AllyBrain>("partner near", a => a.PartnerNear), new Action<AllyBrain>("wait", a => a.WaitHere())),
                        new Action<AllyBrain>("path", a => a.WalkToPartner()))),
                new Sequence<AllyBrain>("support", new Condition<AllyBrain>("partner hurt", a => a.CanSupport), new Action<AllyBrain>("heal or shield", a => a.Support())),
                new Sequence<AllyBrain>("follow", new Condition<AllyBrain>("partner far", a => a.PartnerFar), new Action<AllyBrain>("catch up", a => a.CatchUp())),
                new Action<AllyBrain>("fight", a => a.Fight())));
    }
}
