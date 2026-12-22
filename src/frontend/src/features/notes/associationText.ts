import type { ProjectAssociation } from './api';

/** The state of an item's project, and what follows from it, in words. */
export function associationText(association: ProjectAssociation): string {
  const { mode, effective } = association;
  if (mode === 'none') return 'None (set here)';
  if (mode === 'project') {
    return `${association.projectName ?? 'Unknown project'}${association.projectArchived ? ' (archived)' : ''} (set here)`;
  }
  if (!effective.projectId) return 'None (inherited)';
  return `${effective.projectName} (inherited from ${effective.sourceFolderName})`;
}

/** A short marker for the tree: the project that applies, and whether it is set here. */
export function associationMarker(
  association: ProjectAssociation,
): { text: string; description: string; kind: string } | null {
  const { mode, effective } = association;
  if (mode === 'none') {
    return {
      text: 'none',
      description: 'No project (set here)',
      kind: 'none',
    };
  }
  if (!effective.projectName) return null;
  const short = effective.projectName.slice(0, 3).toUpperCase();
  return mode === 'project'
    ? {
        text: short,
        description: `Project ${effective.projectName} (set here)`,
        kind: 'explicit',
      }
    : {
        text: short,
        description: `Project ${effective.projectName} (inherited)`,
        kind: 'inherited',
      };
}
