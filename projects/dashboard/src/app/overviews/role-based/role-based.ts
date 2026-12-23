import { Component, computed, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Building2, ChevronRight, House, LucideAngularModule, Settings, UserRound } from 'lucide-angular';
import { OvContent, OvFilters } from '../../ov/board/ov-board';
import { RoleBoard } from '../../ov/board/board.model';
import { ROLE_BOARDS, ROLE_HEAD_ICONS } from './role-based.data';

/** Role-based Dashboard: one board of KPIs and panels per user role, switched by tabs or the role select */
@Component({
  selector: 'app-role-based-dashboard',
  standalone: true,
  imports: [RouterLink, LucideAngularModule, OvContent, OvFilters],
  templateUrl: './role-based.html',
  styleUrls: ['./role-based.css'],
})
export class RoleBasedDashboard {
  protected readonly roles = ROLE_BOARDS;
  /** Key of the selected role */
  readonly role = signal(ROLE_BOARDS[0]?.key ?? '');
  protected readonly board = computed<RoleBoard>(() => this.roles.find((r) => r.key === this.role()) ?? this.roles[0]!);
  protected readonly headIcon = computed(() => ROLE_HEAD_ICONS[this.board().key] ?? this.board().icon);

  protected readonly House = House;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Settings = Settings;
  protected readonly UserRound = UserRound;
  protected readonly Building2 = Building2;

  select(key: string): void {
    this.role.set(key);
  }
}
