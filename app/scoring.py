"""Small, deterministic cricket scoring engine for the first-innings MVP."""
from dataclasses import dataclass, asdict

@dataclass
class Innings:
    runs: int = 0
    wickets: int = 0
    legal_balls: int = 0
    total_overs: int = 20
    striker: str = "Batter 1"
    non_striker: str = "Batter 2"
    bowler: str = "Bowler 1"
    status: str = "live"

    @property
    def overs_text(self) -> str:
        return f"{self.legal_balls // 6}.{self.legal_balls % 6}"

    def snapshot(self):
        data = asdict(self)
        data["overs"] = self.overs_text
        data["run_rate"] = round(self.runs / (self.legal_balls / 6), 2) if self.legal_balls else 0.0
        return data

def apply_delivery(state: Innings, runs: int = 0, extra: str = "none",
                   wicket: bool = False, completed_runs: int | None = None):
    """Apply one delivery.

    extra: none, wide, no_ball, bye, leg_bye.
    Runs is batter runs for a normal/no-ball delivery, or completed runs for wides.
    Bye/leg-bye and wides/no-balls are not legal balls; byes/leg-byes are legal.
    """
    if state.status != "live":
        raise ValueError("This innings is not live.")
    if state.wickets >= 10:
        raise ValueError("All out.")
    if state.legal_balls >= state.total_overs * 6:
        state.status = "completed"
        raise ValueError("Overs limit reached.")
    if runs < 0 or runs > 6:
        raise ValueError("Runs must be between 0 and 6.")
    if extra not in {"none", "wide", "no_ball", "bye", "leg_bye"}:
        raise ValueError("Unsupported extra type.")

    if extra == "wide":
        state.runs += 1 + runs
        if runs % 2:
            state.striker, state.non_striker = state.non_striker, state.striker
        legal = False
    elif extra == "no_ball":
        state.runs += 1 + runs
        legal = False
        if runs % 2:
            state.striker, state.non_striker = state.non_striker, state.striker
    elif extra in {"bye", "leg_bye"}:
        state.runs += runs
        legal = True
        if runs % 2:
            state.striker, state.non_striker = state.non_striker, state.striker
    else:
        state.runs += runs
        legal = True
        if runs % 2:
            state.striker, state.non_striker = state.non_striker, state.striker

    if wicket:
        state.wickets += 1
    if legal:
        state.legal_balls += 1
        if state.legal_balls % 6 == 0:
            state.striker, state.non_striker = state.non_striker, state.striker
    if state.wickets >= 10 or state.legal_balls >= state.total_overs * 6:
        state.status = "completed"
    return state.snapshot()
