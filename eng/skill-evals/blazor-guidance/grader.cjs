'use strict';

const { gradeTrajectory } = require('./grade.cjs');

function registerGraders(registry) {
    registry.register({
        metadata: {
            name: 'blazor-guidance',
            description: 'Checks Blazor contributor guidance answers, tool traces, and workspace changes.',
            behavior: { requiresWorkspace: true },
            determinism: 'complex-static',
            reference: 'reference-based',
            temporalScope: 'trajectory-level',
            costProfile: 'free',
        },
        defaultName(config) {
            return typeof config?.mode === 'string' && config.mode.trim()
                ? `blazor-guidance:${config.mode}` : 'blazor-guidance';
        },
        async grade({ trajectory, config }) {
            if (!trajectory) {
                throw new Error('Blazor guidance grader requires a trajectory.');
            }
            if (typeof trajectory.workDir !== 'string' || !trajectory.workDir.trim()) {
                throw new Error('Blazor guidance grader requires a trajectory workspace.');
            }
            return gradeTrajectory(trajectory, config?.mode, this.defaultName(config));
        },
    });
}

module.exports = { registerGraders };
