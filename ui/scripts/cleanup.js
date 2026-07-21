import { rmSync, existsSync } from 'fs';

const outputDir = 'dist-app';

function cleanup() {
  if (existsSync(outputDir)) {
    console.log('Cleaning up previous dist-app directory...');
    try {
      rmSync(outputDir, { recursive: true, force: true });
      console.log('Cleanup completed successfully.');
    } catch (error) {
      console.warn('Cleanup warning:', error.message);
      console.log('If the error persists, please close any applications using files in dist-app and try again.');
    }
  }
}

cleanup();
