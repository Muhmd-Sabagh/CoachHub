import { describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ShellComponent } from './shell.component';

describe('ShellComponent menu', () => {
  function routes(role: string): string[] {
    const auth = { hasRole: (name: string) => name === role } as unknown as AuthService;
    const none = undefined as never;
    return new ShellComponent(auth, none, none, none, none).navGroups.flatMap(group => group.items.map(item => item.route));
  }

  it('gives administrators the platform and none of the coach pages (P25)', () => {
    expect(routes('Administrator')).toEqual(
      ['/dashboard', '/coaches', '/platform-plans', '/nutrition', '/training', '/fitness-tests', '/accounts', '/audit', '/settings']);
  });

  it('lists every coach page once', () => {
    const coach = routes('Coach');
    expect(coach).toHaveLength(15);
    expect(new Set(coach).size).toBe(15);
    expect(coach).not.toContain('/coaches');
    expect(coach).not.toContain('/accounts');
  });
});
