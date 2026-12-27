import { DatePipe } from '@angular/common';
import { Component, computed, inject, input } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { PlaybookTask } from '../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { ValidationBadge } from '../validation-badge/validation-badge';
import { ValidationHistory } from '../validation-history/validation-history';
import { VersionYamlState } from '../version-yaml/version-yaml-state';
import { YamlViewer } from '../yaml-viewer/yaml-viewer';

/**
 * Read-only content of a version: facts, validation state and runs, review, tasks, YAML. Shared by
 * `/versions/:id` and `/reviews/:versionId`. The page provides `VersionYamlState` and opens it.
 */
@Component({
  selector: 'app-version-details',
  imports: [DatePipe, MatButton, MatIcon, ValidationBadge, ValidationHistory, YamlViewer],
  templateUrl: './version-details.html',
  styleUrl: './version-details.scss',
})
export class VersionDetails {
  readonly version = input.required<PlaybookVersion>();

  protected readonly yaml = inject(VersionYamlState);
  protected readonly canDownload = computed(() =>
    this.version().allowedActions.includes('Download'),
  );

  protected params(task: PlaybookTask): { key: string; value: string }[] {
    return Object.entries(task.params).map(([key, value]) => ({
      key,
      value: typeof value === 'string' ? value : JSON.stringify(value),
    }));
  }

  protected tristate(value: boolean | null | undefined, unset: string): string {
    return value === true ? 'yes' : value === false ? 'no' : unset;
  }
}
