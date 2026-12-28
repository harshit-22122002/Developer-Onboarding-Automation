import { useState } from 'react'
import { send } from '../../api'
import { SelectField, TextField, useValidation } from '../../forms'
import { Icon } from '../../icons'
import type { Catalog, Repository } from '../../types'
import { Drawer, Empty, IconButton, Panel, Tile, AddButton } from '../../ui'
import {
  branch,
  check,
  folderName,
  maxLength,
  meaningful,
  normalizeSubfolder,
  repositoryIdentity,
  repositoryUrl,
  required,
  singleLine,
  subfolder,
  uniqueName,
} from '../../validation'
import { useEditor, useEditorForm } from './section'
import type { EditorProps, SectionProps } from './section'

const DEPENDENCIES: Record<string, { label: string; file: string }> = {
  None: { label: 'None', file: '' },
  Npm: { label: 'npm install', file: 'package.json' },
  DotNet: { label: 'dotnet restore', file: 'the .NET solution or project' },
  Python: { label: 'Python (pip in .venv)', file: 'requirements.txt or pyproject.toml' },
  Yarn: { label: 'yarn install', file: 'package.json' },
  Pnpm: { label: 'pnpm install', file: 'package.json' },
  Maven: { label: 'Maven', file: 'pom.xml' },
  Gradle: { label: 'Gradle', file: 'build.gradle' },
}

const dependencyLabel = (type: string) => DEPENDENCIES[type]?.label ?? type

export function Repositories({
  items,
  catalog,
  projectFolder,
  ...section
}: SectionProps & { items: Repository[]; catalog: Catalog; projectFolder: string }) {
  const editor = useEditor<Repository>(section.action)

  function remove(item: Repository) {
    if (!window.confirm(`Remove ${item.name}?`)) return
    section.mutate(() => send(`/api/repositories/${item.repositoryId}`, 'DELETE'), 'Repository removed.')
  }

  return (
    <>
      <Panel
        flush
        title="Repositories"
        subtitle={
          <>
            Cloned into <span className="mono">DevOnboarding\{projectFolder}</span> on the developer’s computer.
          </>
        }
        actions={<AddButton onClick={() => editor.open('new')}>Add repository</AddButton>}
      >
        {items.length === 0 ? (
          <Empty icon="git">No repositories added.</Empty>
        ) : (
          <ul className="list">
            {items.map((item) => (
              <li key={item.repositoryId}>
                <Tile icon="git" tone="info" />
                <div className="grow">
                  <b>{item.name}</b>
                  <div className="muted small mono break">{item.url}</div>
                </div>
                <span className="chip">
                  <Icon name="git" small />
                  {item.branch}
                </span>
                {item.isPrivate ? <span className="chip">Private</span> : null}
                {item.dependencyType === 'None' ? null : (
                  <span className="chip">
                    {dependencyLabel(item.dependencyType)}
                    {item.workingFolder ? ` in ${item.workingFolder}` : ''}
                  </span>
                )}
                <span className="nowrap">
                  <IconButton icon="edit" label={`Edit ${item.name}`} onClick={() => editor.open(item)} />
                  <IconButton
                    icon="trash"
                    danger
                    label={`Remove ${item.name}`}
                    onClick={() => remove(item)}
                    disabled={section.action.busy}
                  />
                </span>
              </li>
            ))}
          </ul>
        )}
      </Panel>
      {editor.editing ? (
        <RepositoryDrawer
          section={section}
          item={editor.editing === 'new' ? null : editor.editing}
          items={items}
          catalog={catalog}
          projectFolder={projectFolder}
          onClose={editor.close}
        />
      ) : null}
    </>
  )
}

const EMPTY_REPOSITORY = { name: '', url: '', branch: 'main', dependencyType: 'None', workingFolder: '' }

function RepositoryDrawer({
  section,
  item,
  items,
  catalog,
  projectFolder,
  onClose,
}: EditorProps<Repository> & { catalog: Catalog; projectFolder: string }) {
  const { form, change, action, save, drawer } = useEditorForm(
    section,
    item
      ? {
          name: item.name,
          url: item.url,
          branch: item.branch,
          dependencyType: item.dependencyType,
          workingFolder: item.workingFolder ?? '',
        }
      : EMPTY_REPOSITORY,
    onClose,
  )
  const [isPrivate, setIsPrivate] = useState(item?.isPrivate ?? true)
  const others = items.filter((other) => other.repositoryId !== item?.repositoryId)
  const chosenBranch = form.branch.trim() || 'main'
  const installs = form.dependencyType !== 'None'
  const duplicate = others.find(
    (other) => other.branch === chosenBranch && repositoryIdentity(other.url) === repositoryIdentity(form.url),
  )
  const validation = useValidation(
    form,
    {
      name: check(
        form.name,
        required('Enter a repository name.'),
        singleLine('Repository name'),
        maxLength(100, 'Repository name'),
        meaningful('Repository name'),
        uniqueName(
          others.map((other) => other.name),
          'repository',
        ),
      ),
      url:
        repositoryUrl(form.url) ||
        (duplicate ? `This repository and branch are already added as "${duplicate.name}".` : ''),
      branch: branch(form.branch),
      workingFolder: installs ? subfolder(form.workingFolder) : '',
    },
    change,
    action.fields,
  )

  function submit() {
    if (!validation.validate()) return
    const body = {
      name: form.name.trim(),
      url: form.url.trim(),
      branch: chosenBranch,
      dependencyType: form.dependencyType,
      workingFolder: installs ? normalizeSubfolder(form.workingFolder) : '',
      isPrivate,
    }
    if (item)
      save(
        () => send(`/api/repositories/${item.repositoryId}`, 'PUT', { ...body, revision: item.revision }),
        'Repository saved.',
      )
    else save(() => send(`/api/projects/${section.projectId}/repositories`, 'POST', body), 'Repository added.')
  }

  return (
    <Drawer
      {...drawer}
      title={item ? 'Edit repository' : 'Add repository'}
      submitLabel={item ? 'Save changes' : 'Add repository'}
      onSubmit={submit}
      hideError={validation.showsServerError}
    >
      <TextField
        label="Name"
        binding={validation.field('name')}
        counter={100}
        autoComplete="off"
        hint={
          form.name.trim() ? (
            <>
              Folder:{' '}
              <span className="mono">
                {projectFolder}\{folderName(form.name)}
              </span>
            </>
          ) : undefined
        }
      />
      <TextField
        label="Repository URL"
        binding={validation.field('url')}
        placeholder="https://github.com/org/repo.git"
        autoComplete="off"
        spellCheck={false}
        hint="An https:// or git@host:path URL without credentials."
      />
      <TextField
        label="Branch"
        optional
        binding={validation.field('branch')}
        counter={100}
        placeholder="main"
        autoComplete="off"
        spellCheck={false}
        hint="Leave empty to use main."
      />
      <div>
        <label className="check">
          <input type="checkbox" checked={isPrivate} onChange={(event) => setIsPrivate(event.target.checked)} />
          Private repository
        </label>
        <p className="muted small">
          Sets up the developer’s Git name and email, prepares an SSH key for git@ URLs, and checks access before
          cloning.
        </p>
      </div>
      <SelectField label="Install dependencies" binding={validation.field('dependencyType')}>
        {catalog.dependencyTypes.map((type) => (
          <option key={type} value={type}>
            {dependencyLabel(type)}
          </option>
        ))}
      </SelectField>
      {installs ? (
        <TextField
          label="Dependency folder"
          optional
          binding={validation.field('workingFolder')}
          counter={200}
          placeholder="src/web"
          autoComplete="off"
          spellCheck={false}
          hint={`Folder inside the repository that holds ${DEPENDENCIES[form.dependencyType]?.file ?? 'the dependency file'}. Leave empty for the root.`}
        />
      ) : null}
    </Drawer>
  )
}
