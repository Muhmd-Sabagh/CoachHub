import { describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ShellComponent } from './shell.component';

describe('ShellComponent menu', () => {
  function routes(role: string): string[] {
    const auth = { hasRole: (name: string) => name === role } as unknown as AuthService;
    const none = undefined as never;
    return new ShellComponent(auth, none, none, none, none).navGroups.flatMap(group => group.items.map(item => item.route));
  }

  it('shows the coaches page to administrators only', () => {
    expect(routes('Administrator')).toContain('/coaches');
    expect(routes('Coach')).not.toContain('/coaches');
  });

  it('lists every other page once for both roles', () => {
    const coach = routes('Coach');
    expect(coach).toHaveLength(14);
    expect(new Set(coach).size).toBe(14);
    expect(routes('Administrator').filter(route => route !== '/coaches')).toEqual(coach);
  });
});
